using System.Collections;
using System.Diagnostics;
using System.Reflection;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class SessionBoundaryVerifierTests
{
    [Fact]
    public async Task EmptyOverlay_MatchesPhysicalOneShotAndDoesNotWrite()
    {
        using var workspace = new TempWorkspace("empty");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        const string source = "export const x: number = \"bad\";\n";
        workspace.Write("main.ts", source);

        var physical = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);
        using var snapshot = ProjectSnapshot.Create(workspace.Root, FileOverlay.Empty);
        var captured = await snapshot.CompileAsync(emit: false);

        Assert.Equal([2322], physical.Diagnostics.Select(static d => d.Code).ToArray());
        Assert.Equal(
            physical.Diagnostics.Select(static d => (d.Code, d.FilePath, d.Span)).ToArray(),
            captured.Diagnostics.Select(static d => (d.Code, d.FilePath, d.Span)).ToArray());
        Assert.Equal(0, snapshot.Overlay.Count);
        Assert.Equal(source, workspace.Read("main.ts"));
        Assert.False(snapshot.Files[workspace.PathOf("main.ts")].IsOverlay);
        Assert.Equal(ProjectSnapshotFileContent(source), snapshot.Files[workspace.PathOf("main.ts")].ContentVersion);
        using var updated = snapshot.Update(FileOverlay.Empty);
        Assert.Equal(1, updated.Generation);
        Assert.Equal(
            captured.Diagnostics.Select(static d => d.Code).ToArray(),
            (await updated.CompileAsync(emit: false)).Diagnostics.Select(static d => d.Code).ToArray());
    }

    [Fact]
    public async Task OverlayModify_UsesBufferWithoutWritingPhysicalFile()
    {
        using var workspace = new TempWorkspace("modify");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const x: number = 1;\n");
        var overlay = FileOverlay.Create()
            .WithFile("main.ts", "export const x: number = \"bad\";\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root, overlay);
        var physical = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);
        var captured = await snapshot.CompileAsync(emit: false);

        Assert.False(physical.HasErrors);
        Assert.Equal([2322], captured.Diagnostics.Select(static d => d.Code).ToArray());
        Assert.Equal("export const x: number = 1;\n", workspace.Read("main.ts"));
        var main = snapshot.Files[workspace.PathOf("main.ts")];
        Assert.True(main.IsOverlay);
        Assert.Equal(ProjectSnapshotFileContent("export const x: number = \"bad\";\n"), main.ContentVersion);
        Assert.Equal("export const x: number = \"bad\";\n", System.Text.Encoding.UTF8.GetString(snapshot.FileSystem.ReadAllBytes(workspace.PathOf("main.ts"))));
    }

    [Fact]
    public async Task OverlayAddsMissingFile_ForExplicitFiles_OnCreateAndUpdate()
    {
        using var workspace = new TempWorkspace("explicit-add");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts","added.ts"]}
            """);
        workspace.Write("main.ts", "import { added } from \"./added\";\nexport const result: number = added;\n");
        var overlay = FileOverlay.Create()
            .WithFile("added.ts", "export const added: number = 7;\n");

        using var fromBase = ProjectSnapshot.Create(workspace.Root);
        using var updated = fromBase.Update(overlay);
        using var createdWithOverlay = ProjectSnapshot.Create(workspace.Root, overlay);

        var baseResult = await fromBase.CompileAsync(emit: false);
        var updatedResult = await updated.CompileAsync(emit: false);
        var createdResult = await createdWithOverlay.CompileAsync(emit: false);

        Assert.Contains(baseResult.Diagnostics, static d => d.Code is 6053 or 2307);
        Assert.False(updatedResult.HasErrors, Describe(updatedResult));
        Assert.False(createdResult.HasErrors, Describe(createdResult));
        Assert.Contains(workspace.PathOf("added.ts"), updated.Project.SourceFiles);
        Assert.True(updated.Files[workspace.PathOf("added.ts")].IsOverlay);
        Assert.False(workspace.Exists("added.ts"));
    }

    [Fact]
    public async Task OverlayAddsFileInNewNestedSubdirectory_ForIncludeGlob_OnCreateAndUpdate()
    {
        using var workspace = new TempWorkspace("include-subdir");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"include":["src/**/*.ts"]}
            """);
        workspace.Write("src/main.ts", "import { added } from \"./feature/deep/added\";\nexport const result: number = added;\n");
        var overlay = FileOverlay.Create()
            .WithFile("src/feature/deep/added.ts", "export const added: number = 9;\n");

        using var fromBase = ProjectSnapshot.Create(workspace.Root);
        using var updated = fromBase.Update(overlay);
        using var createdWithOverlay = ProjectSnapshot.Create(workspace.Root, overlay);

        Assert.False((await updated.CompileAsync(emit: false)).HasErrors, "updated snapshot should compile");
        Assert.False((await createdWithOverlay.CompileAsync(emit: false)).HasErrors, "initial overlay snapshot should compile");
        Assert.Contains(workspace.PathOf("src/feature/deep/added.ts"), updated.Project.SourceFiles);
        Assert.Contains(workspace.PathOf("src/feature/deep/added.ts"), createdWithOverlay.Project.SourceFiles);
        Assert.Contains(workspace.PathOf("src/feature/deep/added.ts"), updated.ModulePaths);
        Assert.False(Directory.Exists(workspace.PathOf("src/feature")));
        Assert.True(updated.FileSystem.DirectoryExists(workspace.PathOf("src/feature")));
        Assert.True(updated.FileSystem.DirectoryExists(workspace.PathOf("src/feature/deep")));
    }

    [Fact]
    public async Task OverlayDeleteAndRename_KeepsOldSnapshotImmutableAndDiskUntouched()
    {
        using var workspace = new TempWorkspace("delete-rename");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"include":["*.ts"]}
            """);
        workspace.Write("main.ts", "import { value } from \"./old\";\nexport const result: number = value;\n");
        workspace.Write("old.ts", "export const value = 1;\n");

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);

        var deleteOverlay = FileOverlay.Create().WithDelete("old.ts");
        using var deleted = baseSnapshot.Update(deleteOverlay);
        var deletedResult = await deleted.CompileAsync(emit: false);
        Assert.Contains(deletedResult.Diagnostics, static d => d.Code == 2307);
        Assert.False(deleted.FileExistsOrThrowIfMissing(workspace.PathOf("old.ts")));
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);
        Assert.True(workspace.Exists("old.ts"));

        var renameOverlay = FileOverlay.Create()
            .WithDelete("old.ts")
            .WithFile("renamed.ts", "export const value = 2;\n")
            .WithFile("main.ts", "import { value } from \"./renamed\";\nexport const result: number = value;\n");
        using var renamed = baseSnapshot.Update(renameOverlay);
        var renamedResult = await renamed.CompileAsync(emit: false);
        Assert.False(renamedResult.HasErrors, Describe(renamedResult));
        Assert.Contains(workspace.PathOf("renamed.ts"), renamed.ModulePaths);
        Assert.DoesNotContain(workspace.PathOf("old.ts"), renamed.ModulePaths);
        Assert.True(renamed.Files[workspace.PathOf("renamed.ts")].IsOverlay);

        File.Delete(workspace.PathOf("old.ts"));
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);
        Assert.Equal("export const value = 1;\n", System.Text.Encoding.UTF8.GetString(baseSnapshot.FileSystem.ReadAllBytes(workspace.PathOf("old.ts"))));
        Assert.Contains("./old", workspace.Read("main.ts"));
        Assert.False(workspace.Exists("renamed.ts"));
    }

    [Fact]
    public async Task OverlayMultipleFilesAndCircularImports_UseBufferedContents()
    {
        using var workspace = new TempWorkspace("circular");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "import { a } from \"./a\";\nexport const main: number = a;\n");
        workspace.Write("a.ts", "export const a: string = \"physical\";\n");
        workspace.Write("b.ts", "export const b = 1;\n");
        var overlay = FileOverlay.Create()
            .WithFile("main.ts", "import { a } from \"./a\";\nexport const main: number = a;\n")
            .WithFile("a.ts", "import { b } from \"./b\";\nexport const a: number = b;\n")
            .WithFile("b.ts", "import { a } from \"./a\";\nexport const b: number = \"overlay-error\";\nexport type A = typeof a;\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root, overlay);
        var result = await snapshot.CompileAsync(emit: false);

        var error = Assert.Single(result.Diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(2322, error.Code);
        Assert.Equal(workspace.PathOf("b.ts"), error.FilePath, ignoreCase: OperatingSystem.IsWindows());
        Assert.Contains(workspace.PathOf("a.ts"), snapshot.ModulePaths);
        Assert.Contains(workspace.PathOf("b.ts"), snapshot.ModulePaths);
        Assert.Contains("overlay-error", System.Text.Encoding.UTF8.GetString(snapshot.FileSystem.ReadAllBytes(workspace.PathOf("b.ts"))));
        Assert.Contains("physical", workspace.Read("a.ts"));
        Assert.Contains("export const b = 1", workspace.Read("b.ts"));
    }

    [Fact]
    public async Task TsconfigOverlay_ChangesOptionsAndIncludeWithoutWritingDisk()
    {
        using var workspace = new TempWorkspace("tsconfig");
        const string physicalConfig = """
            {"compilerOptions":{"strict":false,"outDir":"physical-out","noEmit":true},"files":["src/main.ts"]}
            """;
        workspace.Write("tsconfig.json", physicalConfig);
        workspace.Write("src/main.ts", "export function identity(value) { return value; }\n");
        const string overlayConfig = """
            {"compilerOptions":{"strict":true,"outDir":"overlay-out","noEmit":true},"include":["src/**/*.ts"]}
            """;
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", overlayConfig)
            .WithFile("src/added.ts", "export const added: number = 1;\n");

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var updated = baseSnapshot.Update(overlay);
        using var created = ProjectSnapshot.Create(workspace.Root, overlay);

        Assert.False(baseSnapshot.Project.Options.Strict);
        Assert.True(updated.Project.Options.Strict);
        Assert.True(created.Project.Options.Strict);
        Assert.Equal(workspace.PathOf("overlay-out"), updated.Project.Options.OutDir);
        Assert.Contains(workspace.PathOf("src/added.ts"), updated.Project.SourceFiles);
        Assert.Contains(workspace.PathOf("src/main.ts"), updated.Project.SourceFiles);
        Assert.True(updated.Files[workspace.PathOf("tsconfig.json")].IsOverlay);
        Assert.Equal(physicalConfig, workspace.Read("tsconfig.json"));
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);
        Assert.Contains((await updated.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 7006);
        Assert.Contains((await created.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 7006);
    }

    [Fact]
    public async Task ExtendsConfig_OverlayAndPhysicalRefresh()
    {
        using var workspace = new TempWorkspace("extends");
        workspace.Write("tsconfig.json", """
            {"extends":"./configs/base.json","files":["main.ts"]}
            """);
        workspace.Write("configs/base.json", """
            {"compilerOptions":{"strict":false,"noEmit":true}}
            """);
        workspace.Write("main.ts", "export function identity(value) { return value; }\n");

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.False(baseSnapshot.Project.Options.Strict);
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);

        var overlayBase = FileOverlay.Create(workspace.Root)
            .WithFile("configs/base.json", "{\"compilerOptions\":{\"strict\":true,\"noEmit\":true}}\n");
        using var overlaid = baseSnapshot.Update(overlayBase);
        Assert.True(overlaid.Project.Options.Strict);
        Assert.Contains((await overlaid.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 7006);
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);

        var virtualExtends = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", """
                {"extends":"./virtual/base.json","files":["main.ts"]}
                """)
            .WithFile("virtual/base.json", "{\"compilerOptions\":{\"strict\":true,\"noEmit\":true}}\n");
        using var virtualSnapshot = ProjectSnapshot.Create(workspace.Root, virtualExtends);
        Assert.True(virtualSnapshot.Project.Options.Strict);
        Assert.Contains((await virtualSnapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 7006);

        workspace.Write("configs/base.json", "{\"compilerOptions\":{\"strict\":true,\"noEmit\":true}}\n");
        using var refreshed = await baseSnapshot.RefreshAsync();
        Assert.True(refreshed.Project.Options.Strict);
        Assert.False(baseSnapshot.Project.Options.Strict);
    }

    [Fact]
    public async Task PackageJsonOverlay_ControlsNodeNextModuleFormatWithoutLeaking()
    {
        using var workspace = new TempWorkspace("package-overlay");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("main.ts", "export const value = 1;\n");
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("package.json", "{\"type\":\"module\"}\n");

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var overlaySnapshot = baseSnapshot.Update(overlay);
        var mainPath = workspace.PathOf("main.ts");

        Assert.Equal(ModuleFormat.CommonJs, ResolveFormat(baseSnapshot, mainPath));
        Assert.Equal(ModuleFormat.EsModule, ResolveFormat(overlaySnapshot, mainPath));
        Assert.Equal(ModuleFormat.CommonJs, ResolveFormat(baseSnapshot, mainPath));
        Assert.Equal("{\"type\":\"commonjs\"}\n", workspace.Read("package.json"));
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);
        Assert.False((await overlaySnapshot.CompileAsync(emit: false)).HasErrors);
        Assert.Equal(ModuleFormat.EsModule, ResolveFormat(overlaySnapshot, workspace.PathOf("main.ts")));
        using var deletedPackageSnapshot = baseSnapshot.Update(overlay.WithDelete("package.json"));
        Assert.False(deletedPackageSnapshot.FileSystem.FileExists(workspace.PathOf("package.json")));
        Assert.Equal(ModuleFormat.CommonJs, ResolveFormat(deletedPackageSnapshot, mainPath));
        Assert.False((await deletedPackageSnapshot.CompileAsync(emit: false)).HasErrors);
    }

    [Fact]
    public async Task JsonModuleOverlay_ChangesTypeCheckingAndDeclarationEmit()
    {
        using var workspace = new TempWorkspace("json");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"module":"esnext","moduleResolution":"bundler","resolveJsonModule":true,"esModuleInterop":true,"declaration":true,"outDir":"out","noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("data.json", "{\"value\":\"old\"}\n");
        workspace.Write("main.ts", "import data from \"./data.json\";\nexport const n: number = data.value;\n");
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("data.json", "{\"value\":1}\n");

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var overlaySnapshot = baseSnapshot.Update(overlay);

        Assert.Contains((await baseSnapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2322);
        var overlaidResult = await overlaySnapshot.CompileAsync(emit: false);
        Assert.False(overlaidResult.HasErrors, Describe(overlaidResult));
        Assert.Equal("{\"value\":\"old\"}\n", workspace.Read("data.json"));
        Assert.True(overlaySnapshot.Files[workspace.PathOf("data.json")].IsOverlay);
    }

    [Fact]
    public async Task EmitTrue_UsesOverlayOutDirAndOverlaySourceOnly()
    {
        using var workspace = new TempWorkspace("emit");
        const string physicalConfig = """
            {"compilerOptions":{"target":"es2022","module":"esnext","strict":true,"outDir":"physical-out"},"files":["main.ts"]}
            """;
        workspace.Write("tsconfig.json", physicalConfig);
        workspace.Write("main.ts", "export const value = \"physical\";\n");
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", """
                {"compilerOptions":{"target":"es2022","module":"esnext","strict":true,"outDir":"snapshot-out"},"files":["main.ts"]}
                """)
            .WithFile("main.ts", "export const value = \"overlay-first\";\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root, overlay);
        var first = await snapshot.CompileAsync(emit: true);
        Assert.False(first.HasErrors, Describe(first));
        var output = workspace.PathOf("snapshot-out/main.js");
        Assert.True(File.Exists(output));
        Assert.Contains("overlay-first", File.ReadAllText(output));
        Assert.DoesNotContain("physical", File.ReadAllText(output));
        Assert.False(Directory.Exists(workspace.PathOf("physical-out")));
        Assert.Equal("export const value = \"physical\";\n", workspace.Read("main.ts"));
        Assert.Equal(physicalConfig, workspace.Read("tsconfig.json"));
        Assert.Contains(
            first.EmittedFiles,
            path => string.Equals(Path.GetFullPath(path), output, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

        var nextOverlay = overlay.WithFile("main.ts", "export const value = \"overlay-second\";\n");
        using var updated = snapshot.Update(nextOverlay);
        var second = await updated.CompileAsync(emit: true);
        Assert.False(second.HasErrors, Describe(second));
        Assert.Contains("overlay-second", File.ReadAllText(output));
        Assert.DoesNotContain("overlay-first", File.ReadAllText(output));
        Assert.False(Directory.Exists(workspace.PathOf("physical-out")));

        var replay = await snapshot.CompileAsync(emit: true);
        Assert.False(replay.HasErrors, Describe(replay));
        Assert.Contains("overlay-first", File.ReadAllText(output));
        Assert.DoesNotContain("overlay-second", File.ReadAllText(output));
    }

    [Fact]
    public void FileOverlay_BaseDirectoryRelativeAndAbsolutePaths()
    {
        using var overlayBase = new TempWorkspace("overlay-base");
        using var project = new TempWorkspace("overlay-project");
        var absolutePath = overlayBase.PathOf("absolute.ts");
        var overlay = FileOverlay.Create(overlayBase.Root)
            .WithFile("src/./relative.ts", "relative")
            .WithFile(absolutePath, "absolute");

        Assert.Equal(2, overlay.Count);
        Assert.All(overlay.Paths, static path => Assert.True(Path.IsPathFullyQualified(path)));
        var fs = new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, project.Root);
        Assert.True(fs.FileExists(overlayBase.PathOf("src/relative.ts")));
        Assert.False(fs.FileExists(project.PathOf("src/relative.ts")));
        Assert.Equal("relative", System.Text.Encoding.UTF8.GetString(fs.ReadAllBytes(overlayBase.PathOf("src/relative.ts"))));
        Assert.Equal("absolute", System.Text.Encoding.UTF8.GetString(fs.ReadAllBytes(absolutePath)));

        var caseVariant = overlayBase.PathOf("SRC/RELATIVE.TS");
        if (OperatingSystem.IsWindows())
        {
            Assert.True(fs.FileExists(caseVariant));
            Assert.Equal("relative", System.Text.Encoding.UTF8.GetString(fs.ReadAllBytes(caseVariant)));
        }

        var relativeOverlay = FileOverlay.Create().WithFile("sub/rel.ts", "from-project");
        var relativeFs = new OverlayFileSystem(PhysicalFileSystem.Instance, relativeOverlay, project.Root);
        Assert.True(relativeFs.FileExists(project.PathOf("sub/rel.ts")));
        Assert.False(relativeFs.FileExists(overlayBase.PathOf("sub/rel.ts")));
        Assert.Equal(
            [project.PathOf("sub")],
            relativeFs.EnumerateDirectories(project.Root).ToArray(),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    [Fact]
    public void FileOverlay_DeleteRestoreAndMissingPaths()
    {
        using var workspace = new TempWorkspace("delete-missing");
        workspace.Write("physical.ts", "disk");
        var physical = workspace.PathOf("physical.ts");
        var missing = workspace.PathOf("missing.ts");
        var overlay = FileOverlay.Create().WithDelete("physical.ts").WithDelete("missing.ts");
        var fs = new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, workspace.Root);

        Assert.False(fs.FileExists(physical));
        Assert.False(fs.FileExists(missing));
        Assert.Throws<FileNotFoundException>(() => fs.ReadAllBytes(physical));
        Assert.Throws<FileNotFoundException>(() => fs.ReadAllBytes(missing));
        Assert.Empty(fs.EnumerateFiles(workspace.Root));
        Assert.Contains("disk", workspace.Read("physical.ts"));

        var restored = overlay.WithFile("physical.ts", "overlay");
        var restoredFs = new OverlayFileSystem(PhysicalFileSystem.Instance, restored, workspace.Root);
        Assert.True(restoredFs.FileExists(physical));
        Assert.Equal("overlay", System.Text.Encoding.UTF8.GetString(restoredFs.ReadAllBytes(physical)));

        var removed = restored.Remove("physical.ts");
        var removedFs = new OverlayFileSystem(PhysicalFileSystem.Instance, removed, workspace.Root);
        Assert.Equal("disk", System.Text.Encoding.UTF8.GetString(removedFs.ReadAllBytes(physical)));
        Assert.Equal([physical], removedFs.EnumerateFiles(workspace.Root).ToArray());
    }

    [Fact]
    public void ProjectGetter_DeepCopiesAllWritableOptionsCollectionsAndExplicitFlags()
    {
        using var workspace = new TempWorkspace("deep-clone");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022", "module": "nodenext", "moduleResolution": "nodenext", "jsx": "react-jsx",
                "lib": ["es2022", "dom"], "types": [], "typeRoots": ["types"],
                "customConditions": ["custom"], "moduleSuffixes": [".a", ".b"], "rootDirs": ["src", "gen"],
                "paths": {"@x/*": ["src/x/*", "alt/x/*"]}, "strict": true, "declaration": true,
                "jsxFactory": "h", "jsxFragmentFactory": "F", "jsxImportSource": "preact", "reactNamespace": "R",
                "rootDir": "src", "outDir": "out", "declarationDir": "dts", "baseUrl": ".",
                "sourceRoot": "src", "mapRoot": "maps", "newLine": "lf"
              },
              "files": ["src/main.ts"]
            }
            """);
        workspace.Write("src/main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var first = snapshot.Project;
        var second = snapshot.Project;
        Assert.NotSame(first, second);
        Assert.NotSame(first.Options, second.Options);
        Assert.NotSame(first.SourceFiles, second.SourceFiles);
        Assert.NotSame(first.FileInclusionReasons, second.FileInclusionReasons);
        Assert.NotSame(first.TypeDirectiveFiles, second.TypeDirectiveFiles);
        Assert.NotSame(first.Options.Paths, second.Options.Paths);
        Assert.NotSame(first.Options.Paths["@x/*"], second.Options.Paths["@x/*"]);
        Assert.Equal(first.Options.Paths["@x/*"], second.Options.Paths["@x/*"]);
        Assert.True(first.Options.HasExplicitTarget);
        Assert.True(first.Options.HasExplicitModule);
        Assert.True(first.Options.HasExplicitModuleResolution);
        Assert.True(first.Options.HasExplicitJsx);
        Assert.True(first.Options.HasExplicitLib);
        Assert.True(first.Options.HasExplicitTypes);
        Assert.True(first.Options.HasExplicitTypeRoots);

        var clonerType = typeof(ProjectSnapshot).Assembly.GetType("TypeScriptCS.Session.SnapshotProjectCloner", throwOnError: true)!;
        var cloneOptions = clonerType.GetMethod("CloneOptions", BindingFlags.Public | BindingFlags.Static)!;
        var copied = (CompilerOptions)cloneOptions.Invoke(null, [first.Options])!;
        var publicWritable = typeof(CompilerOptions).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(static property => property.SetMethod is { IsPublic: true })
            .ToArray();
        var publicFlags = typeof(CompilerOptions).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(static property => property.Name.StartsWith("HasExplicit", StringComparison.Ordinal))
            .ToArray();
        foreach (var property in publicWritable.Concat(publicFlags))
        {
            Assert.True(
                DeepEquivalent(property.GetValue(first.Options), property.GetValue(copied)),
                $"CloneOptions did not preserve {property.Name}");
        }

        var copiedPaths = copied.Paths["@x/*"] as string[];
        Assert.NotNull(copiedPaths);
        copiedPaths[0] = "mutated";
        Assert.Equal("src/x/*", first.Options.Paths["@x/*"][0]);
        copied.CustomConditions = ["new"];
        Assert.Equal("custom", first.Options.CustomConditions[0]);

        first.Options.Strict = false;
        first.Options.Target = "es5";
        first.Options.Paths = new Dictionary<string, IReadOnlyList<string>>
        {
            ["@x/*"] = ["mutated"],
        };
        ((string[])first.SourceFiles)[0] = workspace.PathOf("tampered.ts");
        ((Dictionary<string, string>)first.FileInclusionReasons).Clear();
        ((HashSet<string>)first.TypeDirectiveFiles).Clear();
        var third = snapshot.Project;
        Assert.True(third.Options.Strict);
        Assert.Equal("es2022", third.Options.Target);
        Assert.Equal(["src/x/*", "alt/x/*"], third.Options.Paths["@x/*"]);
        Assert.Equal(workspace.PathOf("src/main.ts"), Assert.Single(third.SourceFiles));
        Assert.Contains(workspace.PathOf("src/main.ts"), third.FileInclusionReasons.Keys);
        Assert.Empty(third.TypeDirectiveFiles);
    }

    [Fact]
    public void ProjectGetter_PreservesOmittedOptionFlagsAndDefaults()
    {
        using var workspace = new TempWorkspace("omitted-options");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"noEmit\":true},\"files\":[\"main.ts\"]}");
        workspace.Write("main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var options = snapshot.Project.Options;

        Assert.False(options.HasExplicitTarget);
        Assert.False(options.HasExplicitModule);
        Assert.False(options.HasExplicitModuleResolution);
        Assert.False(options.HasExplicitJsx);
        Assert.False(options.HasExplicitLib);
        Assert.False(options.HasExplicitTypes);
        Assert.False(options.HasExplicitTypeRoots);
        Assert.Equal("es2025", options.Target);
        Assert.Equal("es2022", options.Module);
        Assert.Equal("bundler", options.ModuleResolution);
        Assert.Equal("preserve", options.Jsx);
        Assert.Empty(options.Lib);
        Assert.Empty(options.Types);
        Assert.Empty(options.TypeRoots);
    }

    [Fact]
    public async Task Dispose_IsIdempotentAndGuardsSnapshotOperations()
    {
        using var workspace = new TempWorkspace("dispose");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"noEmit\":true},\"files\":[\"main.ts\"]}");
        workspace.Write("main.ts", "export const value = 1;\n");
        var snapshot = ProjectSnapshot.Create(workspace.Root);
        var files = snapshot.Files;
        var project = snapshot.Project;
        snapshot.Dispose();
        snapshot.Dispose();

        Assert.True(snapshot.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => snapshot.Update());
        Assert.Throws<ObjectDisposedException>(() => snapshot.WithOverlay(FileOverlay.Empty));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await snapshot.RefreshAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await snapshot.CompileAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await snapshot.CompileSnapshotAsync());
        Assert.Throws<ObjectDisposedException>(() => snapshot.CompileSnapshot());
        Assert.Same(files, snapshot.Files);
        Assert.NotSame(project, snapshot.Project);
        Assert.True(snapshot.FileSystem.FileExists(workspace.PathOf("main.ts")));
    }

    [Fact]
    public async Task DefaultOneShot_PhysicalSemanticsAndOldSnapshotImmutability()
    {
        using var workspace = new TempWorkspace("one-shot");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const value: number = 1;\n");

        Assert.False(Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false).HasErrors);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);

        workspace.Write("main.ts", "export const value: number = \"changed-on-disk\";\n");
        Assert.Contains(
            Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false).Diagnostics,
            static d => d.Code == 2322);
        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);
        using var refreshed = await snapshot.RefreshAsync();
        Assert.Contains((await refreshed.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2322);
        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);
    }

    [Fact]
    public async Task OverlayAddsMissingImportedJsonFile_OnUpdate()
    {
        using var workspace = new TempWorkspace("missing-json");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"module":"esnext","moduleResolution":"bundler","resolveJsonModule":true,"esModuleInterop":true,"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "import data from \"./added.json\";\nexport const n: number = data.value;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.Contains((await baseSnapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2307);
        var overlay = FileOverlay.Create().WithFile("added.json", "{\"value\":42}\n");

        using var updated = baseSnapshot.Update(overlay);
        var result = await updated.CompileAsync(emit: false);

        Assert.False(result.HasErrors, Describe(result));
        Assert.Contains(workspace.PathOf("added.json"), updated.ModulePaths);
        Assert.True(updated.Files[workspace.PathOf("added.json")].IsOverlay);
        Assert.False(workspace.Exists("added.json"));
    }

    [Fact]
    public void PackageJsonOverlay_ReusedResolverDoesNotLeakPackageCacheAcrossSnapshots()
    {
        using var workspace = new TempWorkspace("package-cache");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","noEmit":true},"files":["node_modules/pkg/main.ts"]}
            """);
        workspace.Write("node_modules/pkg/package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("node_modules/pkg/main.ts", "export const value = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var overlaySnapshot = baseSnapshot.Update(
            FileOverlay.Create(workspace.Root).WithFile("node_modules/pkg/package.json", "{\"type\":\"module\"}\n"));
        var main = workspace.PathOf("node_modules/pkg/main.ts");
        var sharedResolver = new ModuleResolver(baseSnapshot.Project.Options);

        using (CompilationFileSystem.Use(baseSnapshot.FileSystem))
        {
            Assert.Equal(ModuleFormat.CommonJs, sharedResolver.GetFileModuleFormat(main));
            Assert.Equal(ModuleFormat.CommonJs, ModuleResolver.Default.GetFileModuleFormat(main));
        }

        using (CompilationFileSystem.Use(overlaySnapshot.FileSystem))
        {
            Assert.Equal(ModuleFormat.EsModule, sharedResolver.GetFileModuleFormat(main));
            Assert.Equal(ModuleFormat.EsModule, ModuleResolver.Default.GetFileModuleFormat(main));
        }

        using (CompilationFileSystem.Use(baseSnapshot.FileSystem))
        {
            Assert.Equal(ModuleFormat.CommonJs, sharedResolver.GetFileModuleFormat(main));
            Assert.Equal(ModuleFormat.CommonJs, ModuleResolver.Default.GetFileModuleFormat(main));
        }
    }

    [Fact]
    public async Task RefreshAfterPackageJsonDiskChange_LeavesOldSnapshotOnOldFormat()
    {
        using var workspace = new TempWorkspace("refresh-package");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("main.ts", "export const value = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("package.json", "{\"type\":\"module\"}\n");

        using var refreshed = await baseSnapshot.RefreshAsync();

        Assert.Equal(ModuleFormat.CommonJs, ResolveFormat(baseSnapshot, workspace.PathOf("main.ts")));
        Assert.Equal(ModuleFormat.EsModule, ResolveFormat(refreshed, workspace.PathOf("main.ts")));
        Assert.False((await baseSnapshot.CompileAsync(emit: false)).HasErrors);
        Assert.False((await refreshed.CompileAsync(emit: false)).HasErrors);
    }

    [Fact]
    public void SnapshotModulePaths_ExposeNoMutableBackingArray()
    {
        using var workspace = new TempWorkspace("module-paths");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"noEmit\":true},\"files\":[\"main.ts\"]}");
        workspace.Write("main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        Assert.IsNotType<string[]>(snapshot.ModulePaths);
    }

    [Fact]
    public void FileOverlayWithBytes_ClonesInputAndReadResult()
    {
        using var workspace = new TempWorkspace("overlay-bytes");
        var bytes = new byte[] { 1, 2, 3 };
        var overlay = FileOverlay.Create(workspace.Root).WithBytes("blob.bin", bytes);
        bytes[0] = 9;
        var fs = new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, workspace.Root);

        var first = fs.ReadAllBytes(workspace.PathOf("blob.bin"));
        Assert.Equal([1, 2, 3], first);
        first[1] = 9;
        Assert.Equal([1, 2, 3], fs.ReadAllBytes(workspace.PathOf("blob.bin")));
    }

    [Fact]
    public async Task CreateVirtualProjectDirectory_WithRelativeOverlay_UsesProjectDirectoryAsBase()
    {
        using var workspace = new TempWorkspace("virtual-project");
        var virtualProject = workspace.PathOf("virtual-project");
        Assert.False(Directory.Exists(virtualProject));
        var overlay = FileOverlay.Create()
            .WithFile("tsconfig.json", "{\"compilerOptions\":{\"strict\":true,\"noEmit\":true},\"files\":[\"main.ts\"]}")
            .WithFile("main.ts", "export const value: number = 1;\n");

        using var snapshot = ProjectSnapshot.Create(virtualProject, overlay);

        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);
        Assert.False(Directory.Exists(virtualProject));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task CliOneShot_MatchesEmptyOverlaySnapshotAndRefresh()
    {
        using var workspace = new TempWorkspace("cli-consistency");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"esnext","strict":true,"outDir":"out"},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const value: number = \"bad\";\n");

        var invalidCli = await RunCliAsync(workspace.Root, "--noEmit");
        Assert.NotEqual(0, invalidCli.ExitCode);
        Assert.Contains("TS2322", invalidCli.Stdout);
        using var snapshot = ProjectSnapshot.Create(workspace.Root, FileOverlay.Empty);
        Assert.Contains((await snapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2322);

        workspace.Write("main.ts", "export const value: number = 1;\n");
        var validCli = await RunCliAsync(workspace.Root, "--noEmit");
        Assert.Equal(0, validCli.ExitCode);
        Assert.Contains((await snapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2322);
        using var refreshed = await snapshot.RefreshAsync();
        Assert.False((await refreshed.CompileAsync(emit: false)).HasErrors);

        var emitCli = await RunCliAsync(workspace.Root);
        Assert.Equal(0, emitCli.ExitCode);
        var cliOutput = workspace.Read("out/main.js");
        File.Delete(workspace.PathOf("out/main.js"));
        var snapshotEmit = await refreshed.CompileAsync(emit: true);
        Assert.False(snapshotEmit.HasErrors, Describe(snapshotEmit));
        Assert.Equal(cliOutput, workspace.Read("out/main.js"));
    }

    private static bool DeepEquivalent(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left is string || right is string)
        {
            return Equals(left, right);
        }

        if (left is IDictionary leftDictionary && right is IDictionary rightDictionary)
        {
            if (leftDictionary.Count != rightDictionary.Count)
            {
                return false;
            }

            foreach (DictionaryEntry entry in leftDictionary)
            {
                if (!rightDictionary.Contains(entry.Key) ||
                    !DeepEquivalent(entry.Value, rightDictionary[entry.Key]))
                {
                    return false;
                }
            }

            return true;
        }

        if (left is IEnumerable leftEnumerable && right is IEnumerable rightEnumerable)
        {
            var leftItems = leftEnumerable.Cast<object?>().ToArray();
            var rightItems = rightEnumerable.Cast<object?>().ToArray();
            return leftItems.Length == rightItems.Length &&
                leftItems.Zip(rightItems).All(static pair => DeepEquivalent(pair.First, pair.Second));
        }

        return Equals(left, right);
    }

    private static async Task<CliProbeResult> RunCliAsync(string workingDirectory, params string[] arguments)
    {
        var cliAssembly = Path.Combine(AppContext.BaseDirectory, "tscs.dll");
        Assert.True(File.Exists(cliAssembly), $"Missing CLI assembly '{cliAssembly}'.");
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

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start CLI.");
        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(timeout.Token);
            return new CliProbeResult(
                process.ExitCode,
                (await stdoutTask).Replace("\r\n", "\n"),
                (await stderrTask).Replace("\r\n", "\n"));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
    }

    private static ModuleFormat ResolveFormat(ProjectSnapshot snapshot, string filePath)
    {
        using (CompilationFileSystem.Use(snapshot.FileSystem))
        {
            var options = snapshot.Project.Options;
            return new ModuleResolver(options).GetFileModuleFormat(filePath);
        }
    }

    private static string ProjectSnapshotFileContent(string content) =>
        "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

    private static string Describe(CompilationResult result) =>
        string.Join(" | ", result.Diagnostics.Select(static d => $"TS{d.Code}: {d.Message}"));

    private sealed record CliProbeResult(int ExitCode, string Stdout, string Stderr);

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

        public string Read(string relativePath) => File.ReadAllText(PathOf(relativePath));

        public bool Exists(string relativePath) => File.Exists(PathOf(relativePath));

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
}

internal static class ProjectSnapshotVerifierExtensions
{
    public static bool FileExistsOrThrowIfMissing(this ProjectSnapshot snapshot, string path) =>
        snapshot.FileSystem.FileExists(path);
}
