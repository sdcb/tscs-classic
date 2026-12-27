using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class ProjectSnapshotOverlayTests
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    [Fact]
    public void EmptyOverlayMatchesOneShotCompilationWithoutDiskWrites()
    {
        using var workspace = TemporaryWorkspace.Create("empty");
        SeedModifyFixProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        var oneShotBefore = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var snapshotResult = snapshot.CompileSnapshot(overlay: null, emit: false);

        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
        var oneShotAfter = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);

        Assert.Equal(DescribeDiagnostics(oneShotBefore), DescribeDiagnostics(oneShotAfter));
        Assert.Equal(DescribeDiagnostics(oneShotAfter), DescribeDiagnostics(snapshotResult));
        Assert.Equal(
            CompilerExitCodes.FromResult(oneShotAfter, oneShotAfter.Project.Options),
            CompilerExitCodes.FromResult(snapshotResult, snapshotResult.Project.Options));
        Assert.Contains(snapshotResult.Diagnostics, static diagnostic => diagnostic.Code == 2322);
        Assert.Equal(0, snapshot.Overlay.Count);
        Assert.Equal(0L, snapshot.Generation);
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public void OverlayChangesStayInMemoryAndDoNotWriteRulesDirectory()
    {
        using var workspace = TemporaryWorkspace.Create("memory");
        workspace.Write("tsconfig.json", CreateNoEmitConfig(strict: true, "Rules/rules.ts", "Rules/other.ts"));
        workspace.Write("Rules/rules.ts", "export const rule: string = \"original\";\n");
        workspace.Write("Rules/other.ts", "export const obsolete = 1;\n");
        var diskBefore = CaptureDiskTree(workspace.Root);

        var empty = FileOverlay.Empty;
        var baseOverlay = FileOverlay.Create(workspace.Root);
        var modified = baseOverlay.WithFile("Rules/rules.ts", "export const rule: string = \"overlay\";\n");
        var generatedBytes = Utf8NoBom.GetBytes("export const generated: number = 123;\n");
        var added = modified.WithBytes("Rules/generated.ts", generatedBytes);
        Array.Clear(generatedBytes);
        var deleted = added.WithDelete("Rules/other.ts");

        Assert.Equal(0, empty.Count);
        Assert.Equal(0, baseOverlay.Count);
        Assert.Equal(1, modified.Count);
        Assert.Equal(2, added.Count);
        Assert.Equal(3, deleted.Count);
        Assert.Equal(
            ["Rules/generated.ts", "Rules/other.ts", "Rules/rules.ts"],
            deleted.Paths
                .Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToArray());

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var updated = snapshot.Update(deleted);

        var rulesPath = workspace.PathOf("Rules/rules.ts");
        var generatedPath = workspace.PathOf("Rules/generated.ts");
        var deletedPath = workspace.PathOf("Rules/other.ts");
        const string modifiedText = "export const rule: string = \"overlay\";\n";
        const string generatedText = "export const generated: number = 123;\n";

        Assert.True(updated.FileSystem.FileExists(rulesPath));
        Assert.Equal(modifiedText, Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(rulesPath)));
        Assert.True(updated.FileSystem.FileExists(generatedPath));
        Assert.Equal(generatedText, Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(generatedPath)));
        Assert.False(updated.FileSystem.FileExists(deletedPath));
        Assert.True(updated.FileSystem.DirectoryExists(workspace.PathOf("Rules")));
        Assert.Equal(
            ["Rules/generated.ts", "Rules/rules.ts"],
            updated.FileSystem.EnumerateFiles(workspace.PathOf("Rules"))
                .Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToArray());

        var rulesFile = updated.Files.Single(pair => PathsEqual(pair.Key, rulesPath)).Value;
        Assert.True(rulesFile.IsOverlay);
        Assert.Equal((long)Utf8NoBom.GetByteCount(modifiedText), rulesFile.Length);
        Assert.Equal(Sha256Version(modifiedText), rulesFile.ContentVersion);

        var generatedFile = updated.Files.Single(pair => PathsEqual(pair.Key, generatedPath)).Value;
        Assert.True(generatedFile.IsOverlay);
        Assert.Equal((long)Utf8NoBom.GetByteCount(generatedText), generatedFile.Length);
        Assert.Equal(Sha256Version(generatedText), generatedFile.ContentVersion);

        Assert.DoesNotContain(updated.Files.Keys, key => PathsEqual(key, deletedPath));
        Assert.False(File.Exists(generatedPath));
        Assert.True(File.Exists(deletedPath));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
    }

    [Fact]
    public void ProjectPropertyReturnsIndependentOptionsAndArrayCopies()
    {
        using var workspace = TemporaryWorkspace.Create("project-copy");
        SeedDeleteProject(workspace);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var firstProject = snapshot.Project;
        var secondProject = snapshot.Project;
        Assert.NotSame(firstProject, secondProject);
        Assert.NotSame(firstProject.Options, secondProject.Options);
        Assert.NotSame(firstProject.SourceFiles, secondProject.SourceFiles);

        var firstSourceFiles = Assert.IsType<string[]>(firstProject.SourceFiles);
        firstSourceFiles[0] = workspace.PathOf("src/mutated.ts");
        firstProject.Options.Strict = false;
        firstProject.Options.SkipLibCheck = true;
        firstProject.Options.CustomConditions = ["mutated-condition"];

        Assert.Contains(secondProject.SourceFiles, path => PathsEqual(path, workspace.PathOf("src/main.ts")));
        Assert.True(secondProject.Options.EffectiveStrict);
        Assert.False(secondProject.Options.SkipLibCheck);
        Assert.Empty(secondProject.Options.CustomConditions);

        var freshProject = snapshot.Project;
        Assert.Contains(freshProject.SourceFiles, path => PathsEqual(path, workspace.PathOf("src/main.ts")));
        Assert.True(freshProject.Options.EffectiveStrict);
        Assert.False(freshProject.Options.SkipLibCheck);
        Assert.Empty(freshProject.Options.CustomConditions);
        Assert.Empty(snapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
    }

    [Fact]
    public void UpdateCreatesImmutableSnapshotsAndPreservesPriorOverlayResults()
    {
        using var workspace = TemporaryWorkspace.Create("immutable");
        SeedModifyFixProject(workspace);
        using var rootSnapshot = ProjectSnapshot.Create(workspace.Root);

        workspace.Write("src/dep.ts", "export const value: string = \"disk\";\n");
        var diskAfterExplicitMutation = CaptureDiskTree(workspace.Root);

        var initialResult = rootSnapshot.CompileSnapshot(overlay: null, emit: false);
        var initialDiagnostics = DescribeDiagnostics(initialResult);
        var initialDiagnostic = Assert.Single(initialDiagnostics);
        Assert.Equal(2322, initialDiagnostic.Code);
        Assert.Equal("Type 'number' is not assignable to type 'string'.", initialDiagnostic.Message);

        var fixedOverlay = BuildModifyFixOverlay(workspace.Root);
        using var fixedSnapshot = rootSnapshot.Update(fixedOverlay);
        Assert.Equal(1L, fixedSnapshot.Generation);
        var fixedResult = fixedSnapshot.CompileSnapshot(overlay: null, emit: false);
        Assert.Empty(fixedResult.Diagnostics);

        Assert.Equal(initialDiagnostics, DescribeDiagnostics(rootSnapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.Empty(fixedSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);

        var secondOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/dep.ts", "export const value: boolean = true;\n");
        using var secondSnapshot = fixedSnapshot.Update(secondOverlay);
        Assert.Equal(2L, secondSnapshot.Generation);
        var secondResult = secondSnapshot.CompileSnapshot(overlay: null, emit: false);
        var secondDiagnostic = Assert.Single(DescribeDiagnostics(secondResult));
        Assert.Equal(2322, secondDiagnostic.Code);
        Assert.Equal("Type 'boolean' is not assignable to type 'string'.", secondDiagnostic.Message);

        Assert.Equal(initialDiagnostics, DescribeDiagnostics(rootSnapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.Empty(fixedSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
        Assert.Equal(
            DescribeDiagnostics(secondResult),
            DescribeDiagnostics(secondSnapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.Equal(0, rootSnapshot.Overlay.Count);
        Assert.Equal(1, fixedSnapshot.Overlay.Count);
        Assert.Equal(diskAfterExplicitMutation, CaptureDiskTree(workspace.Root));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task OverlayCanAddMissingExplicitFileWithoutWritingToDisk()
    {
        using var workspace = TemporaryWorkspace.Create("add");
        SeedAddFileProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var missingResult = snapshot.CompileSnapshot(overlay: null, emit: false);
        var oneShot = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);

        Assert.Equal(DescribeDiagnostics(oneShot), DescribeDiagnostics(missingResult));
        Assert.Contains(missingResult.Diagnostics, static diagnostic => diagnostic.Code == 6053);
        Assert.DoesNotContain(missingResult.Diagnostics, static diagnostic => diagnostic.Code == 18003);
        Assert.Equal(2, CompilerExitCodes.FromResult(missingResult, missingResult.Project.Options));

        var cliMissing = await RunCliAsync(workspace.Root, "--project", "tsconfig.json", "--pretty", "false");
        Assert.Equal(CompilerExitCodes.FromResult(missingResult, missingResult.Project.Options), cliMissing.ExitCode);
        Assert.Equal(FormatSnapshotDiagnostics(workspace.Root, missingResult), NormalizeNewlines(cliMissing.Stdout));
        Assert.Equal(string.Empty, NormalizeNewlines(cliMissing.Stderr));

        var addedPath = workspace.PathOf("src/added.ts");
        var addedOverlay = BuildAddFileOverlay(workspace.Root);
        using var updated = snapshot.Update(addedOverlay);
        var addedResult = updated.CompileSnapshot(overlay: null, emit: false);

        Assert.Empty(addedResult.Diagnostics);
        Assert.Equal(0, CompilerExitCodes.FromResult(addedResult, addedResult.Project.Options));
        Assert.Contains(updated.Project.SourceFiles, path => PathsEqual(path, addedPath));
        Assert.Contains(updated.ModulePaths, path => PathsEqual(path, addedPath));
        Assert.True(updated.FileSystem.FileExists(addedPath));
        Assert.Equal(
            "export const added: number = 7;\n",
            Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(addedPath)));
        var addedFile = updated.Files.Single(pair => PathsEqual(pair.Key, addedPath)).Value;
        Assert.True(addedFile.IsOverlay);

        Assert.Equal(
            DescribeDiagnostics(missingResult),
            DescribeDiagnostics(snapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.False(File.Exists(addedPath));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public void DeletedImportedFileMatchesModelAndRemoveCancelsDeletion()
    {
        using var workspace = TemporaryWorkspace.Create("delete");
        SeedDeleteProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.Empty(snapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);

        var deletedOverlay = FileOverlay.Create(workspace.Root).WithDelete("src/dep.ts");
        using var deletedSnapshot = snapshot.Update(deletedOverlay);
        var deletedResult = deletedSnapshot.CompileSnapshot(overlay: null, emit: false);

        var diagnostic = Assert.Single(deletedResult.Diagnostics);
        Assert.Equal(2307, diagnostic.Code);
        Assert.True(
            PathsEqual(workspace.PathOf("src/main.ts"), diagnostic.FilePath),
            $"Expected TS2307 in src/main.ts, got '{diagnostic.FilePath}'.");
        Assert.Equal(
            "Cannot find module './dep' or its corresponding type declarations.",
            diagnostic.Message);
        Assert.Equal(2, CompilerExitCodes.FromResult(deletedResult, deletedResult.Project.Options));

        var depPath = workspace.PathOf("src/dep.ts");
        Assert.False(deletedSnapshot.FileSystem.FileExists(depPath));
        Assert.DoesNotContain(deletedSnapshot.Files.Keys, key => PathsEqual(key, depPath));
        Assert.Empty(snapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
        Assert.True(File.Exists(depPath));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));

        var restoredOverlay = deletedOverlay.Remove("src/dep.ts");
        Assert.Equal(0, restoredOverlay.Count);
        Assert.Equal(1, deletedOverlay.Count);

        using var restoredSnapshot = deletedSnapshot.Update(restoredOverlay);
        Assert.Equal(2L, restoredSnapshot.Generation);
        Assert.Empty(restoredSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
        Assert.True(restoredSnapshot.FileSystem.FileExists(depPath));
        Assert.Contains(restoredSnapshot.Files.Keys, key => PathsEqual(key, depPath));

        Assert.Equal(
            DescribeDiagnostics(deletedResult),
            DescribeDiagnostics(deletedSnapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public void RenameOverlayUpdatesDeletedAddedImportAndTsconfigAtOnce()
    {
        using var workspace = TemporaryWorkspace.Create("rename");
        SeedRenameProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.Empty(baseSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);

        var overlay = BuildRenameOverlay(workspace.Root);
        using var renamedSnapshot = baseSnapshot.Update(overlay);
        var renamedResult = renamedSnapshot.CompileSnapshot(overlay: null, emit: false);

        var diagnostic = Assert.Single(renamedResult.Diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.True(PathsEqual(workspace.PathOf("src/main.ts"), diagnostic.FilePath));
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
        Assert.Equal(2, Assert.Single(DescribeDiagnostics(renamedResult)).Line);

        var mainPath = workspace.PathOf("src/main.ts");
        var legacyPath = workspace.PathOf("src/legacy.ts");
        var replacementPath = workspace.PathOf("src/replacement.ts");
        var sourceFiles = renamedSnapshot.Project.SourceFiles;
        Assert.Contains(sourceFiles, path => PathsEqual(path, mainPath));
        Assert.Contains(sourceFiles, path => PathsEqual(path, replacementPath));
        Assert.DoesNotContain(sourceFiles, path => PathsEqual(path, legacyPath));
        Assert.Contains(renamedSnapshot.ModulePaths, path => PathsEqual(path, replacementPath));
        Assert.DoesNotContain(renamedSnapshot.ModulePaths, path => PathsEqual(path, legacyPath));
        Assert.False(renamedSnapshot.FileSystem.FileExists(legacyPath));
        Assert.True(renamedSnapshot.FileSystem.FileExists(replacementPath));
        Assert.Contains(renamedSnapshot.Files.Keys, key => PathsEqual(key, replacementPath));
        Assert.DoesNotContain(renamedSnapshot.Files.Keys, key => PathsEqual(key, legacyPath));

        Assert.Empty(baseSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
        Assert.Equal(
            DescribeDiagnostics(renamedResult),
            DescribeDiagnostics(renamedSnapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.True(File.Exists(legacyPath));
        Assert.False(File.Exists(replacementPath));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public void MultiFileOverlayIntroducesCrossFileTypeMismatch()
    {
        using var workspace = TemporaryWorkspace.Create("multi");
        SeedMultiFileProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.Empty(baseSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);

        var overlay = BuildMultiFileOverlay(workspace.Root);
        using var updated = baseSnapshot.Update(overlay);
        var result = updated.CompileSnapshot(overlay: null, emit: false);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.True(PathsEqual(workspace.PathOf("src/app.ts"), diagnostic.FilePath));
        Assert.Equal("Type 'number' is not assignable to type 'string'.", diagnostic.Message);
        Assert.Equal(3, Assert.Single(DescribeDiagnostics(result)).Line);

        Assert.Contains(
            "name: number;",
            Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(workspace.PathOf("src/model.ts"))),
            StringComparison.Ordinal);
        Assert.Contains(
            "name: 42",
            Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(workspace.PathOf("src/app.ts"))),
            StringComparison.Ordinal);
        Assert.Empty(baseSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public void TsconfigOverlayTogglesStrictAndChangesDiagnosticsWithoutDiskWrite()
    {
        using var workspace = TemporaryWorkspace.Create("tsconfig");
        SeedStrictConfigProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.False(baseSnapshot.Project.Options.EffectiveStrict);
        Assert.Empty(baseSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);

        var overlay = BuildTsconfigOverlay(workspace.Root);
        using var strictSnapshot = baseSnapshot.Update(overlay);
        Assert.True(strictSnapshot.Project.Options.EffectiveStrict);
        var strictResult = strictSnapshot.CompileSnapshot(overlay: null, emit: false);

        var diagnostic = Assert.Single(strictResult.Diagnostics);
        Assert.Equal(7006, diagnostic.Code);
        Assert.True(PathsEqual(workspace.PathOf("src/loose.ts"), diagnostic.FilePath));
        Assert.Equal("Parameter 'value' implicitly has an 'any' type.", diagnostic.Message);
        Assert.Equal(1, Assert.Single(DescribeDiagnostics(strictResult)).Line);

        Assert.Empty(baseSnapshot.CompileSnapshot(overlay: null, emit: false).Diagnostics);
        Assert.Contains("\"strict\": false", workspace.Read("tsconfig.json"), StringComparison.Ordinal);
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public async Task PreCanceledTokensThrowAndLeaveExistingSnapshotCompilable()
    {
        using var workspace = TemporaryWorkspace.Create("cancel");
        SeedModifyFixProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var baseline = DescribeDiagnostics(snapshot.CompileSnapshot(overlay: null, emit: false));
        var cancellationToken = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProjectSnapshot.CreateAsync(workspace.Root, overlay: null, cancellationToken: cancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            snapshot.RefreshAsync(overlay: null, cancellationToken: cancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            snapshot.CompileAsync(emit: false, cancellationToken: cancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            snapshot.CompileSnapshotAsync(overlay: null, emit: false, cancellationToken: cancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            snapshot.CompileSnapshotAsync(BuildModifyFixOverlay(workspace.Root), emit: false, cancellationToken: cancellationToken));

        Assert.False(snapshot.IsDisposed);
        Assert.Equal(baseline, DescribeDiagnostics(snapshot.CompileSnapshot(overlay: null, emit: false)));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Trait("Category", "Integration")]
    [Theory]
    [InlineData("empty")]
    [InlineData("modify")]
    [InlineData("add")]
    [InlineData("delete")]
    [InlineData("rename")]
    [InlineData("multi")]
    [InlineData("tsconfig")]
    public async Task DifferentialMatrixMatchesCliWithZeroMismatches(string state)
    {
        using var snapshotWorkspace = TemporaryWorkspace.Create($"matrix-{state}-snapshot");
        SeedDifferentialProject(snapshotWorkspace, state);
        var snapshotOverlay = BuildDifferentialOverlay(snapshotWorkspace.Root, state);
        using var snapshot = ProjectSnapshot.Create(snapshotWorkspace.Root);
        var snapshotResult = snapshot.CompileSnapshot(snapshotOverlay, emit: false);

        using var cliWorkspace = TemporaryWorkspace.Create($"matrix-{state}-cli");
        SeedDifferentialProject(cliWorkspace, state);
        var cliOverlay = BuildDifferentialOverlay(cliWorkspace.Root, state);
        MaterializeOverlay(cliOverlay, cliWorkspace.Root);

        var cli = await RunCliAsync(cliWorkspace.Root, "--project", "tsconfig.json", "--pretty", "false");
        var snapshotExitCode = CompilerExitCodes.FromResult(snapshotResult, snapshotResult.Project.Options);
        var snapshotStdout = FormatSnapshotDiagnostics(snapshotWorkspace.Root, snapshotResult);
        var cliStdout = NormalizeNewlines(cli.Stdout);
        var cliStderr = NormalizeNewlines(cli.Stderr);

        var mismatches = new List<string>();
        if (snapshotExitCode != cli.ExitCode)
        {
            mismatches.Add($"exit code: snapshot={snapshotExitCode}, cli={cli.ExitCode}");
        }

        if (!string.Equals(snapshotStdout, cliStdout, StringComparison.Ordinal))
        {
            mismatches.Add($"stdout:\n--- snapshot ---\n{snapshotStdout}--- cli ---\n{cliStdout}--- end ---");
        }

        if (cliStderr.Length != 0)
        {
            mismatches.Add($"stderr: expected empty, cli='{cliStderr}'");
        }

        Assert.True(
            mismatches.Count == 0,
            $"Overlay matrix state '{state}' recorded {mismatches.Count} mismatch(es).\n{string.Join('\n', mismatches)}");

        var expectedCodes = ExpectedDifferentialCodes(state);
        var actualCodes = snapshotResult.Diagnostics
            .Select(static diagnostic => diagnostic.Code)
            .Order()
            .ToArray();
        Assert.Equal(expectedCodes, actualCodes);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task EmitTrueOverlayMatchesCliOutputFilesAndBytes()
    {
        using var snapshotWorkspace = TemporaryWorkspace.Create("emit-snapshot");
        SeedEmitProject(snapshotWorkspace);
        using var snapshot = ProjectSnapshot.Create(snapshotWorkspace.Root);
        var snapshotOverlay = BuildEmitOverlay(snapshotWorkspace.Root);
        var result = snapshot.CompileSnapshot(snapshotOverlay, emit: true);

        Assert.Empty(result.Diagnostics);
        Assert.False(result.EmitSkipped);
        var snapshotExitCode = CompilerExitCodes.FromResult(result, result.Project.Options);
        Assert.Equal(0, snapshotExitCode);
        var snapshotStdout = FormatSnapshotDiagnostics(snapshotWorkspace.Root, result);
        Assert.Equal(string.Empty, snapshotStdout);

        var emittedFiles = result.EmittedFiles
            .Select(path => NormalizeProjectRelativePath(snapshotWorkspace.Root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(emittedFiles);
        Assert.Contains("dist/main.js", emittedFiles);
        Assert.True(
            Directory.Exists(snapshotWorkspace.PathOf("dist")),
            "Snapshot emit:true did not create the temporary dist output directory.");
        var snapshotOutputsOnDisk = Directory.EnumerateFiles(
                snapshotWorkspace.PathOf("dist"),
                "*",
                SearchOption.AllDirectories)
            .Select(path => NormalizeProjectRelativePath(snapshotWorkspace.Root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(snapshotOutputsOnDisk, emittedFiles);

        var snapshotBytes = emittedFiles.ToDictionary(
            path => path,
            path => File.ReadAllBytes(snapshotWorkspace.PathOf(path)),
            StringComparer.Ordinal);
        var snapshotMainOutput = Encoding.UTF8.GetString(snapshotBytes["dist/main.js"]);
        Assert.Contains("overlay-marker", snapshotMainOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("base-marker", snapshotMainOutput, StringComparison.Ordinal);
        Assert.Equal("export const message = \"base-marker\";\n", snapshotWorkspace.Read("src/main.ts"));

        using var cliWorkspace = TemporaryWorkspace.Create("emit-cli");
        SeedEmitProject(cliWorkspace);
        var cliOverlay = BuildEmitOverlay(cliWorkspace.Root);
        MaterializeOverlay(cliOverlay, cliWorkspace.Root);
        var cli = await RunCliAsync(cliWorkspace.Root, "--project", "tsconfig.json", "--pretty", "false");

        Assert.Equal(snapshotExitCode, cli.ExitCode);
        Assert.Equal(snapshotStdout, NormalizeNewlines(cli.Stdout));
        Assert.Equal(string.Empty, NormalizeNewlines(cli.Stderr));
        Assert.True(
            Directory.Exists(cliWorkspace.PathOf("dist")),
            "CLI did not create the temporary dist output directory.");
        var cliOutputsOnDisk = Directory.EnumerateFiles(
                cliWorkspace.PathOf("dist"),
                "*",
                SearchOption.AllDirectories)
            .Select(path => NormalizeProjectRelativePath(cliWorkspace.Root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(emittedFiles, cliOutputsOnDisk);

        foreach (var relativePath in emittedFiles)
        {
            var expected = snapshotBytes[relativePath];
            var actualPath = cliWorkspace.PathOf(relativePath);
            Assert.True(File.Exists(actualPath), $"Missing CLI emitted file '{relativePath}'.");
            var actual = File.ReadAllBytes(actualPath);
            Assert.True(
                expected.AsSpan().SequenceEqual(actual),
                $"Emitted bytes differ for '{relativePath}': snapshot SHA-256 {Convert.ToHexString(SHA256.HashData(expected))}, CLI SHA-256 {Convert.ToHexString(SHA256.HashData(actual))}.");
        }
    }

    [Fact]
    public void RelativePathsWithoutBaseDirectoryResolveAgainstProjectDirectory()
    {
        using var workspace = TemporaryWorkspace.Create("relative");
        SeedDeleteProject(workspace);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var overlay = FileOverlay.Create()
            .WithFile("src/main.ts", "export const result: number = \"overlay\";\n");
        var mainPath = workspace.PathOf("src/main.ts");
        var overlayFileSystem = new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, snapshot.ProjectDirectory);

        Assert.True(overlayFileSystem.FileExists(mainPath));
        Assert.Equal(
            "export const result: number = \"overlay\";\n",
            Encoding.UTF8.GetString(overlayFileSystem.ReadAllBytes(mainPath)));

        using var updated = snapshot.Update(overlay);
        var result = updated.CompileSnapshot(overlay: null, emit: false);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }

    private static int[] ExpectedDifferentialCodes(string state) => state switch
    {
        "empty" => [2322],
        "modify" => [],
        "add" => [],
        "delete" => [2307],
        "rename" => [2322],
        "multi" => [2322],
        "tsconfig" => [7006],
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown differential matrix state."),
    };

    private static void SeedDifferentialProject(TemporaryWorkspace workspace, string state)
    {
        switch (state)
        {
            case "empty":
            case "modify":
                SeedModifyFixProject(workspace);
                break;
            case "add":
                SeedAddFileProject(workspace);
                break;
            case "delete":
                SeedDeleteProject(workspace);
                break;
            case "rename":
                SeedRenameProject(workspace);
                break;
            case "multi":
                SeedMultiFileProject(workspace);
                break;
            case "tsconfig":
                SeedStrictConfigProject(workspace);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown differential matrix state.");
        }
    }

    private static FileOverlay BuildDifferentialOverlay(string projectDirectory, string state) => state switch
    {
        "empty" => FileOverlay.Create(projectDirectory),
        "modify" => BuildModifyFixOverlay(projectDirectory),
        "add" => BuildAddFileOverlay(projectDirectory),
        "delete" => FileOverlay.Create(projectDirectory).WithDelete("src/dep.ts"),
        "rename" => BuildRenameOverlay(projectDirectory),
        "multi" => BuildMultiFileOverlay(projectDirectory),
        "tsconfig" => BuildTsconfigOverlay(projectDirectory),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown differential matrix state."),
    };

    private static void SeedModifyFixProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", CreateNoEmitConfig(strict: true, "src/main.ts", "src/dep.ts"));
        workspace.Write("src/dep.ts", "export const value: number = 5;\n");
        workspace.Write(
            "src/main.ts",
            "import { value } from \"./dep\";\nexport const result: string = value;\n");
    }

    private static FileOverlay BuildModifyFixOverlay(string projectDirectory) =>
        FileOverlay.Create(projectDirectory)
            .WithFile("src/dep.ts", "export const value: string = \"fixed\";\n");

    private static void SeedAddFileProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", CreateNoEmitConfig(strict: true, "src/main.ts", "src/added.ts"));
        workspace.Write(
            "src/main.ts",
            "import { added } from \"./added\";\nexport const result: number = added;\n");
    }

    private static FileOverlay BuildAddFileOverlay(string projectDirectory) =>
        FileOverlay.Create(projectDirectory)
            .WithFile("src/added.ts", "export const added: number = 7;\n");

    private static void SeedDeleteProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", CreateNoEmitIncludeConfig(strict: true, "src/**/*"));
        workspace.Write("src/dep.ts", "export const value: number = 5;\n");
        workspace.Write(
            "src/main.ts",
            "import { value } from \"./dep\";\nexport const result: number = value;\n");
    }

    private static void SeedRenameProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", CreateNoEmitConfig(strict: true, "src/main.ts", "src/legacy.ts"));
        workspace.Write("src/legacy.ts", "export const legacyValue: number = 5;\n");
        workspace.Write(
            "src/main.ts",
            "import { legacyValue } from \"./legacy\";\nexport const result: number = legacyValue;\n");
    }

    private static FileOverlay BuildRenameOverlay(string projectDirectory) =>
        FileOverlay.Create(projectDirectory)
            .WithDelete("src/legacy.ts")
            .WithFile("src/replacement.ts", "export const renamedValue: string = \"nine\";\n")
            .WithFile(
                "src/main.ts",
                "import { renamedValue } from \"./replacement\";\nexport const result: number = renamedValue;\n")
            .WithFile(
                "tsconfig.json",
                CreateNoEmitConfig(strict: true, "src/main.ts", "src/replacement.ts"));

    private static void SeedMultiFileProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", CreateNoEmitConfig(strict: true, "src/app.ts", "src/model.ts"));
        workspace.Write(
            "src/model.ts",
            "export interface User {\n  id: number;\n  name: string;\n}\n");
        workspace.Write(
            "src/app.ts",
            "import { User } from \"./model\";\nconst user: User = { id: 1, name: \"Ada\" };\nexport const label: string = user.name;\n");
    }

    private static FileOverlay BuildMultiFileOverlay(string projectDirectory) =>
        FileOverlay.Create(projectDirectory)
            .WithFile(
                "src/model.ts",
                "export interface User {\n  id: number;\n  name: number;\n}\n")
            .WithFile(
                "src/app.ts",
                "import { User } from \"./model\";\nconst user: User = { id: 1, name: 42 };\nexport const label: string = user.name;\n");

    private static void SeedStrictConfigProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", CreateNoEmitConfig(strict: false, "src/loose.ts"));
        workspace.Write("src/loose.ts", "export function identity(value) { return value; }\n");
    }

    private static FileOverlay BuildTsconfigOverlay(string projectDirectory) =>
        FileOverlay.Create(projectDirectory)
            .WithFile("tsconfig.json", CreateNoEmitConfig(strict: true, "src/loose.ts"));

    private static void SeedEmitProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": true,
                "rootDir": "src",
                "outDir": "dist",
                "skipDefaultLibCheck": true
              },
              "files": ["src/main.ts"]
            }
            """ + "\n");
        workspace.Write("src/main.ts", "export const message = \"base-marker\";\n");
    }

    private static FileOverlay BuildEmitOverlay(string projectDirectory) =>
        FileOverlay.Create(projectDirectory)
            .WithFile("src/main.ts", "export const message = \"overlay-marker\";\n");

    private static string CreateNoEmitConfig(bool strict, params string[] files)
    {
        var strictLiteral = strict ? "true" : "false";
        var fileList = string.Join(", ", files.Select(static file => $"\"{file}\""));
        return $$"""
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": {{strictLiteral}},
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": [{{fileList}}]
            }
            """ + "\n";
    }

    private static string CreateNoEmitIncludeConfig(bool strict, params string[] include)
    {
        var strictLiteral = strict ? "true" : "false";
        var includeList = string.Join(", ", include.Select(static pattern => $"\"{pattern}\""));
        return $$"""
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": {{strictLiteral}},
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "include": [{{includeList}}]
            }
            """ + "\n";
    }

    private static void MaterializeOverlay(FileOverlay overlay, string targetDirectory)
    {
        var overlayFileSystem = new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, targetDirectory);
        foreach (var path in overlay.Paths)
        {
            var fullPath = Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(targetDirectory, path));
            var relativePath = Path.GetRelativePath(targetDirectory, fullPath);
            if (Path.IsPathRooted(relativePath) ||
                relativePath == ".." ||
                relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Overlay path '{fullPath}' escapes '{targetDirectory}'.");
            }

            var destination = Path.Combine(targetDirectory, relativePath);
            if (overlayFileSystem.FileExists(fullPath))
            {
                var directory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(destination, overlayFileSystem.ReadAllBytes(fullPath));
            }
            else if (File.Exists(destination))
            {
                File.Delete(destination);
            }
        }
    }

    private static string FormatSnapshotDiagnostics(string projectDirectory, CompilationResult result)
    {
        var builder = new StringBuilder();
        foreach (var diagnostic in result.Diagnostics
                     .OrderBy(static item => item.FilePath, StringComparer.Ordinal)
                     .ThenBy(static item => item.Span.Start))
        {
            var severity = diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => "error",
                DiagnosticSeverity.Warning => "warning",
                _ => "message",
            };
            if (string.IsNullOrEmpty(diagnostic.FilePath))
            {
                builder.Append(severity)
                    .Append(" TS")
                    .Append(diagnostic.Code)
                    .Append(": ")
                    .Append(diagnostic.Message)
                    .Append('\n');
                continue;
            }

            var fullPath = Path.GetFullPath(diagnostic.FilePath);
            var source = FindSource(result, fullPath);
            if (source is null)
            {
                throw new InvalidOperationException($"Cannot locate source text for diagnostic file '{diagnostic.FilePath}'.");
            }

            var position = source.GetLinePosition(diagnostic.Span.Start);
            var displayPath = Path.GetRelativePath(projectDirectory, fullPath).Replace('\\', '/');
            builder.Append(displayPath)
                .Append('(')
                .Append(position.Line + 1)
                .Append(',')
                .Append(position.Character + 1)
                .Append("): ")
                .Append(severity)
                .Append(" TS")
                .Append(diagnostic.Code)
                .Append(": ")
                .Append(diagnostic.Message)
                .Append('\n');
        }

        return builder.ToString();
    }

    private static DiagnosticReport[] DescribeDiagnostics(CompilationResult result) =>
        result.Diagnostics.Select(diagnostic => DescribeDiagnostic(result, diagnostic)).ToArray();

    private static DiagnosticReport DescribeDiagnostic(CompilationResult result, Diagnostic diagnostic)
    {
        var position = string.IsNullOrEmpty(diagnostic.FilePath)
            ? null
            : FindSource(result, Path.GetFullPath(diagnostic.FilePath))?.GetLinePosition(diagnostic.Span.Start);
        return new DiagnosticReport(
            diagnostic.FilePath,
            diagnostic.Span.Start,
            diagnostic.Span.Length,
            position is { } value ? value.Line + 1 : 0,
            position is { } character ? character.Character + 1 : 0,
            diagnostic.Severity,
            diagnostic.Code,
            diagnostic.Message);
    }

    private static SourceText? FindSource(CompilationResult result, string fullPath)
    {
        foreach (var file in result.Files)
        {
            if (PathsEqual(file.Source.FilePath, fullPath))
            {
                return file.Source;
            }
        }

        return File.Exists(fullPath) ? SourceText.FromFile(fullPath) : null;
    }

    private static string[] CaptureDiskTree(string root)
    {
        var entries = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, directory).Replace('\\', '/');
            entries.Add($"dir:{relative}");
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(file);
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            entries.Add(
                $"file:{relative}:{bytes.Length}:{Convert.ToHexString(SHA256.HashData(bytes))}:{Convert.ToBase64String(bytes)}");
        }

        entries.Sort(StringComparer.Ordinal);
        return entries.ToArray();
    }

    private static async Task<CliExecution> RunCliAsync(string workingDirectory, params string[] arguments)
    {
        var cliAssembly = Path.Combine(AppContext.BaseDirectory, "tscs.dll");
        Assert.True(File.Exists(cliAssembly), $"Missing CLI test build '{cliAssembly}'.");
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrWhiteSpace(host))
        {
            host = "dotnet";
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = host,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(cliAssembly);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start the CLI process.");
        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                throw new TimeoutException($"CLI probe timed out: {string.Join(' ', arguments)}");
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            return new CliExecution(process.ExitCode, stdout, stderr);
        }
        finally
        {
            if (!process.HasExited)
            {
                KillProcessTree(process);
            }
        }
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
    }

    private static string NormalizeNewlines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string NormalizeProjectRelativePath(string root, string path)
    {
        var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
        if (Path.IsPathRooted(relative) ||
            relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Path '{path}' escapes '{root}'.");
        }

        return relative.Replace('\\', '/');
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), PathComparison);

    private static string Sha256Version(string content) =>
        "sha256:" + Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(content))).ToLowerInvariant();

    private sealed record DiagnosticReport(
        string FilePath,
        int SpanStart,
        int SpanLength,
        int Line,
        int Column,
        DiagnosticSeverity Severity,
        int Code,
        string Message);

    private sealed record CliExecution(int ExitCode, string Stdout, string Stderr);

    private sealed class TemporaryWorkspace : IDisposable
    {
        private TemporaryWorkspace(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static TemporaryWorkspace Create(string label)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "tscs-project-snapshot-tests",
                $"{label}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            return new TemporaryWorkspace(root);
        }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public string Read(string relativePath) => File.ReadAllText(PathOf(relativePath), Utf8NoBom);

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
