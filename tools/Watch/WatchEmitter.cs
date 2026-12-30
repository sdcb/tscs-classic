using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Emit.SourceMap;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Watch;

internal sealed record WatchEmitOutcome(
    CompilationResult Result,
    int PlannedCount,
    int WrittenCount,
    int UnchangedCount);

/// <summary>
/// Emits the same artifacts as the cold compiler pipeline owned by
/// <c>src/TypeScriptCS.Core/Compilation/Compilation.cs</c> (EmitFiles/GenerateFileEmit
/// at the day/watch-1230 base), then writes only artifacts whose bytes differ from disk.
/// Keeping candidate generation and the physical write decision here lets the standalone
/// watch host preserve cold-output byte parity without putting watch policy into Core.
/// </summary>
internal static class WatchEmitter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<WatchEmitOutcome> EmitAsync(
        ProjectSnapshot snapshot,
        CompilationResult checkedResult,
        Action<IReadOnlyList<string>, IReadOnlyList<string>> registerIgnoredOutputs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(checkedResult);
        ArgumentNullException.ThrowIfNull(registerIgnoredOutputs);

        using var fileSystemScope = CompilationFileSystem.Use(snapshot.FileSystem, cancellationToken);
        return await Task.Run(
            () => EmitCore(checkedResult, registerIgnoredOutputs, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    private static WatchEmitOutcome EmitCore(
        CompilationResult checkedResult,
        Action<IReadOnlyList<string>, IReadOnlyList<string>> registerIgnoredOutputs,
        CancellationToken cancellationToken)
    {
        var project = checkedResult.Project;
        var options = project.Options;
        var files = checkedResult.Files;
        var projectDiagnostics = checkedResult.ProjectDiagnostics.ToList();
        var emitted = new List<string>();
        var emitSkipped = false;
        var planned = 0;
        var written = 0;
        var unchanged = 0;

        if (!options.NoEmit)
        {
            var hasAnyDiagnostics = projectDiagnostics.Count > 0 ||
                files.Any(static file => file.Diagnostics.Count > 0);
            if (hasAnyDiagnostics && options.NoEmitOnError)
            {
                emitSkipped = true;
            }
            else
            {
                var projectFileIndex = DeclarationEmitter.BuildProjectFileIndex(
                    files.Select(static file => file.Syntax));
                var emissionRoot = GetEmissionRoot(project, files);
                string[] relativePaths;
                try
                {
                    relativePaths = files
                        .Select(file => Path.GetRelativePath(emissionRoot, file.Source.FilePath))
                        .ToArray();
                }
                catch (Exception exception) when (
                    exception is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    relativePaths = files.Select(static file => file.Source.FilePath).ToArray();
                }

                var resolveJsonModule = options.ResolveJsonModule != false;
                var collisionAnalysis = AnalyzeOutputCollisions(project, files, relativePaths, resolveJsonModule);
                projectDiagnostics.AddRange(collisionAnalysis.Diagnostics);
                var blockedOutputPaths = collisionAnalysis.BlockedPaths;
                var hasCollisions = blockedOutputPaths.Count > 0;
                var moduleResolver = new ModuleResolver(options);
                var javaScriptOptionsCache = new ConcurrentDictionary<string, Lazy<JavaScriptEmitOptions>>(
                    StringComparer.Ordinal);

                List<FileEmitResult> results;
                if (options.NoEmitOnError && hasCollisions)
                {
                    emitSkipped = true;
                    results = [];
                }
                else
                {
                    results = new List<FileEmitResult>(files.Count);
                    for (var index = 0; index < files.Count; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        results.Add(GenerateFileEmitWithSufficientStack(
                            project,
                            files[index],
                            relativePaths[index],
                            projectFileIndex,
                            resolveJsonModule,
                            moduleResolver,
                            javaScriptOptionsCache));
                    }

                    if (options.NoEmitOnError)
                    {
                        emitSkipped = results.Any(static result => result.Skipped);
                    }
                    else
                    {
                        emitSkipped = hasCollisions || results.Any(static result => result.Skipped);
                    }
                }

                if (!options.NoEmitOnError || !emitSkipped)
                {
                    var artifacts = new List<EmitArtifact>();
                    foreach (var result in results)
                    {
                        artifacts.AddRange(result.Artifacts);
                    }

                    WriteArtifacts(
                        artifacts,
                        blockedOutputPaths,
                        options.EmitBOM,
                        projectDiagnostics,
                        emitted,
                        registerIgnoredOutputs,
                        cancellationToken,
                        ref planned,
                        ref written,
                        ref unchanged);
                }
            }
        }
        else
        {
            // Keep the planning count honest for projects that match the cold compiler's
            // noEmit result: no candidate outputs exist.
            planned = 0;
        }

        return new WatchEmitOutcome(
            new CompilationResult
            {
                Project = checkedResult.Project,
                Files = checkedResult.Files,
                ProjectDiagnostics = projectDiagnostics,
                EmittedFiles = emitted,
                LoadedLibraryFiles = checkedResult.LoadedLibraryFiles,
                EmitSkipped = emitSkipped,
            },
            planned,
            written,
            unchanged);
    }

    private static void WriteArtifacts(
        IReadOnlyList<EmitArtifact> artifacts,
        IReadOnlySet<string> blockedOutputPaths,
        bool emitBom,
        List<Diagnostic> projectDiagnostics,
        List<string> emitted,
        Action<IReadOnlyList<string>, IReadOnlyList<string>> registerIgnoredOutputs,
        CancellationToken cancellationToken,
        ref int planned,
        ref int written,
        ref int unchanged)
    {
        var candidates = new List<WriteCandidate>(artifacts.Count);
        var ignoredFiles = new List<string>();
        var ignoredDirectories = new HashSet<string>(PathComparer);

        foreach (var artifact in artifacts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (artifact.Path.IndexOf('\0') >= 0)
            {
                var outputDirectory = Path.GetDirectoryName(artifact.Path) ?? string.Empty;
                ReportWriteError(
                    projectDiagnostics,
                    artifact.Path,
                    $"mkdir {outputDirectory.Replace('\\', '/')}: invalid argument");
                continue;
            }

            string fullPath;
            try
            {
                fullPath = PathUtilities.GetFullPath(artifact.Path);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                ReportWriteError(projectDiagnostics, artifact.Path, exception.Message);
                continue;
            }

            if (blockedOutputPaths.Contains(fullPath))
            {
                continue;
            }

            planned++;
            var desiredBytes = GetDesiredBytes(artifact, emitBom);
            var exists = false;
            var unchangedOnDisk = false;
            if (desiredBytes is not null)
            {
                try
                {
                    if (File.Exists(fullPath))
                    {
                        exists = true;
                        unchangedOnDisk = File.ReadAllBytes(fullPath).AsSpan().SequenceEqual(desiredBytes);
                    }
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or ArgumentException or
                        NotSupportedException or PathTooLongException)
                {
                    // Leave the decision to the write pass so its exception is reported as TS5033.
                    exists = false;
                    unchangedOnDisk = false;
                }
            }

            if (desiredBytes is not null)
            {
                ignoredFiles.Add(fullPath);
            }

            if (desiredBytes is not null && (!exists || !unchangedOnDisk))
            {
                AddMissingDirectories(ignoredDirectories, Path.GetDirectoryName(fullPath));
            }

            candidates.Add(new WriteCandidate(artifact, fullPath, desiredBytes, unchangedOnDisk));
        }

        // Register output paths before any directory/file mutation. FileSystemWatcher events
        // caused by our own writes are then filtered by the root watcher.
        registerIgnoredOutputs(ignoredFiles, ignoredDirectories.ToArray());

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var artifact = candidate.Artifact;
            if (candidate.DesiredBytes is null)
            {
                emitted.Add(artifact.Path);
                unchanged++;
                continue;
            }

            if (candidate.UnchangedOnDisk)
            {
                emitted.Add(artifact.Path);
                unchanged++;
                continue;
            }

            var directory = Path.GetDirectoryName(artifact.Path);
            try
            {
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException or
                    NotSupportedException or PathTooLongException)
            {
                ReportWriteError(
                    projectDiagnostics,
                    artifact.Path,
                    FormatWriteErrorDetail(artifact.Path, directory, exception, creatingDirectory: true));
                continue;
            }

            try
            {
                File.WriteAllBytes(candidate.FullPath, candidate.DesiredBytes);
                emitted.Add(artifact.Path);
                written++;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException or
                    NotSupportedException or PathTooLongException)
            {
                ReportWriteError(
                    projectDiagnostics,
                    artifact.Path,
                    FormatWriteErrorDetail(artifact.Path, directory, exception, creatingDirectory: false));
            }
        }
    }

    private static void AddMissingDirectories(HashSet<string> directories, string? directory)
    {
        var missing = new List<string>();
        while (!string.IsNullOrEmpty(directory))
        {
            string fullPath;
            try
            {
                fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return;
            }

            if (Directory.Exists(fullPath))
            {
                foreach (var pending in missing)
                {
                    directories.Add(pending);
                }

                return;
            }

            if (File.Exists(fullPath))
            {
                // The output parent can name an existing input file (for example
                // outDir: "main.ts"). That path is not a directory we will create or own;
                // registering it as an ignored directory would suppress source change events.
                return;
            }

            missing.Add(fullPath);
            var parent = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(parent) || PathComparer.Equals(parent, fullPath))
            {
                return;
            }

            directory = parent;
        }
    }

    // Provenance: mirrors the cold stack guard in
    // src/TypeScriptCS.Core/Compilation/Compilation.cs (RunOnLargeStack and
    // GenerateFileEmitWithSufficientStack) so deep nested statements reach the
    // same emitter on a bounded 32 MiB stack instead of overflowing the default thread.
    private static FileEmitResult GenerateFileEmitWithSufficientStack(
        CompilerProject project,
        FileCompilation file,
        string relativePath,
        Dictionary<string, SourceFileSyntax> projectFileIndex,
        bool resolveJsonModule,
        ModuleResolver moduleResolver,
        ConcurrentDictionary<string, Lazy<JavaScriptEmitOptions>> javaScriptOptionsCache)
    {
        if (!HasDeepStructuredStatements(file.Syntax.Statements))
        {
            return GenerateFileEmit(
                project,
                file,
                relativePath,
                projectFileIndex,
                resolveJsonModule,
                moduleResolver,
                javaScriptOptionsCache);
        }

        return RunOnLargeStack(() => GenerateFileEmit(
            project,
            file,
            relativePath,
            projectFileIndex,
            resolveJsonModule,
            moduleResolver,
            javaScriptOptionsCache));
    }

    private static T RunOnLargeStack<T>(Func<T> action)
    {
        T? result = default;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = action();
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                }
            },
            32 * 1024 * 1024)
        {
            IsBackground = true,
            Name = "tscs watch deep emitter",
        };
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result!;
    }

    private static bool HasDeepStructuredStatements(
        IReadOnlyList<StatementSyntax> statements,
        int threshold = 128)
    {
        var hasStructuredRoot = false;
        for (var index = 0; index < statements.Count; index++)
        {
            if (IsNestedStatementContainer(statements[index]))
            {
                hasStructuredRoot = true;
                break;
            }
        }

        if (!hasStructuredRoot)
        {
            return false;
        }

        var pending = new Stack<(StatementSyntax Statement, int Depth)>();
        for (var index = statements.Count - 1; index >= 0; index--)
        {
            if (IsNestedStatementContainer(statements[index]))
            {
                pending.Push((statements[index], 1));
            }
        }

        while (pending.Count > 0)
        {
            var (statement, depth) = pending.Pop();
            if (depth >= threshold)
            {
                return true;
            }

            switch (statement)
            {
                case BlockSyntax block:
                    Push(block.Statements, depth + 1);
                    break;
                case IfStatementSyntax ifStatement:
                    pending.Push((ifStatement.ThenStatement, depth + 1));
                    if (ifStatement.ElseStatement is not null)
                    {
                        pending.Push((ifStatement.ElseStatement, depth + 1));
                    }

                    break;
                case WhileStatementSyntax whileStatement:
                    pending.Push((whileStatement.Statement, depth + 1));
                    break;
                case DoStatementSyntax doStatement:
                    pending.Push((doStatement.Statement, depth + 1));
                    break;
                case ForStatementSyntax forStatement:
                    pending.Push((forStatement.Statement, depth + 1));
                    break;
                case ForInStatementSyntax forInStatement:
                    pending.Push((forInStatement.Statement, depth + 1));
                    break;
                case ForOfStatementSyntax forOfStatement:
                    pending.Push((forOfStatement.Statement, depth + 1));
                    break;
                case WithStatementSyntax withStatement:
                    pending.Push((withStatement.Statement, depth + 1));
                    break;
                case LabeledStatementSyntax labeledStatement:
                    pending.Push((labeledStatement.Statement, depth + 1));
                    break;
                case TryStatementSyntax tryStatement:
                    pending.Push((tryStatement.TryBlock, depth + 1));
                    if (tryStatement.CatchClause is { } catchClause)
                    {
                        pending.Push((catchClause.Block, depth + 1));
                    }

                    if (tryStatement.FinallyBlock is { } finallyBlock)
                    {
                        pending.Push((finallyBlock, depth + 1));
                    }

                    break;
                case SwitchStatementSyntax switchStatement:
                    foreach (var clause in switchStatement.Clauses)
                    {
                        Push(clause.Statements, depth + 1);
                    }

                    break;
                case ModuleDeclarationSyntax moduleDeclaration:
                    if (moduleDeclaration.ModuleBlock is { } moduleBlock)
                    {
                        Push(moduleBlock.Statements, depth + 1);
                    }
                    else if (moduleDeclaration.Body is StatementSyntax nestedStatement)
                    {
                        pending.Push((nestedStatement, depth + 1));
                    }

                    break;
            }

            void Push(IReadOnlyList<StatementSyntax> children, int childDepth)
            {
                for (var index = children.Count - 1; index >= 0; index--)
                {
                    pending.Push((children[index], childDepth));
                }
            }
        }

        return false;

        static bool IsNestedStatementContainer(StatementSyntax statement) =>
            statement is BlockSyntax or IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax or
                ForStatementSyntax or ForInStatementSyntax or ForOfStatementSyntax or WithStatementSyntax or
                LabeledStatementSyntax or TryStatementSyntax or SwitchStatementSyntax or ModuleDeclarationSyntax;
    }

    private static byte[]? GetDesiredBytes(EmitArtifact artifact, bool emitBom)
    {
        if (artifact.Bytes is not null)
        {
            return artifact.Bytes;
        }

        if (artifact.Text is null)
        {
            return null;
        }

        var textBytes = Utf8NoBom.GetBytes(artifact.Text);
        if (!emitBom || artifact.Path.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return textBytes;
        }

        var bytes = new byte[textBytes.Length + 3];
        bytes[0] = 0xEF;
        bytes[1] = 0xBB;
        bytes[2] = 0xBF;
        Buffer.BlockCopy(textBytes, 0, bytes, 3, textBytes.Length);
        return bytes;
    }

    private static void ReportWriteError(List<Diagnostic> diagnostics, string path, string detail)
    {
        diagnostics.Add(new Diagnostic(
            string.Empty,
            default,
            DiagnosticSeverity.Error,
            5033,
            DiagnosticMessages.Format(5033, path.Replace('\\', '/'), detail)));
    }

    private static string FormatWriteErrorDetail(
        string artifactPath,
        string? directory,
        Exception exception,
        bool creatingDirectory)
    {
        var displayPath = artifactPath.Replace('\\', '/');
        if (creatingDirectory)
        {
            var displayDirectory = (directory ?? string.Empty).Replace('\\', '/');
            if (!string.IsNullOrEmpty(directory) && File.Exists(directory))
            {
                return $"mkdir {displayDirectory}: The system cannot find the path specified.";
            }

            if (exception is UnauthorizedAccessException)
            {
                return $"mkdir {displayDirectory}: Access is denied.";
            }

            return $"mkdir {displayDirectory}: {exception.Message}";
        }

        if (Directory.Exists(artifactPath))
        {
            return $"open {displayPath}: is a directory";
        }

        if (exception is UnauthorizedAccessException)
        {
            return $"open {displayPath}: Access is denied.";
        }

        if (File.Exists(artifactPath))
        {
            try
            {
                if ((File.GetAttributes(artifactPath) & FileAttributes.ReadOnly) != 0)
                {
                    return $"open {displayPath}: Access is denied.";
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        if (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return $"open {displayPath}: The system cannot find the path specified.";
        }

        return $"open {displayPath}: {exception.Message}";
    }

    private static JavaScriptEmitOptions CreateJavaScriptEmitOptions(CompilerOptions options, string moduleKind) =>
        new(moduleKind, options.Target)
        {
            UseDefineForClassFields = options.UseDefineForClassFields,
            ExperimentalDecorators = options.EffectiveExperimentalDecorators,
            PreserveConstEnums = options.PreserveConstEnums == true || options.EffectiveIsolatedModules,
            InlineConstEnums = !options.EffectiveIsolatedModules,
            NoEmitHelpers = options.NoEmitHelpers,
            ImportHelpers = options.ImportHelpers,
            RewriteRelativeImportExtensions = options.RewriteRelativeImportExtensions,
            EmitDecoratorMetadata = options.EffectiveEmitDecoratorMetadata,
            SourceRoot = options.SourceRoot ?? string.Empty,
            MapRoot = options.MapRoot ?? string.Empty,
            InlineSourceMap = options.InlineSourceMap,
            RemoveComments = options.RemoveComments,
            NewLine = string.Equals(options.NewLine, "crlf", StringComparison.OrdinalIgnoreCase)
                ? "\r\n"
                : "\n",
            Jsx = options.Jsx,
            JsxFactory = options.JsxFactory,
            JsxFragmentFactory = options.JsxFragmentFactory,
            JsxImportSource = options.JsxImportSource,
            ReactNamespace = options.ReactNamespace,
        };

    private static string GetJavaScriptOutputExtension(string sourceFilePath, CompilerOptions options)
    {
        if (sourceFilePath.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
            sourceFilePath.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase))
        {
            return ".mjs";
        }

        if (sourceFilePath.EndsWith(".cts", StringComparison.OrdinalIgnoreCase) ||
            sourceFilePath.EndsWith(".cjs", StringComparison.OrdinalIgnoreCase))
        {
            return ".cjs";
        }

        if (options.HasExplicitJsx &&
            string.Equals(options.Jsx, "preserve", StringComparison.OrdinalIgnoreCase) &&
            (sourceFilePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
             sourceFilePath.EndsWith(".jsx", StringComparison.OrdinalIgnoreCase)))
        {
            return ".jsx";
        }

        return ".js";
    }

    private static string GetDeclarationOutputExtension(string sourceFilePath)
    {
        if (sourceFilePath.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
            sourceFilePath.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase))
        {
            return ".d.mts";
        }

        if (sourceFilePath.EndsWith(".cts", StringComparison.OrdinalIgnoreCase) ||
            sourceFilePath.EndsWith(".cjs", StringComparison.OrdinalIgnoreCase))
        {
            return ".d.cts";
        }

        return ".d.ts";
    }

    private static string ApplyDeclarationMapRoot(string declaration, string? mapRoot, string declarationFileName)
    {
        if (string.IsNullOrEmpty(mapRoot))
        {
            return declaration;
        }

        const string marker = "//# sourceMappingURL=";
        var markerIndex = declaration.LastIndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return declaration;
        }

        var mapDirectory = mapRoot.Replace('\\', '/').TrimEnd('/');
        var mapUrl = SourceMapBuilder.EncodeUri(mapDirectory + "/" + declarationFileName + ".map");
        return declaration[..(markerIndex + marker.Length)] + mapUrl;
    }

    private static string ApplySourceMapSourceRoot(string sourceMap, string? sourceRoot)
    {
        if (string.IsNullOrEmpty(sourceRoot))
        {
            return sourceMap;
        }

        var normalized = sourceRoot.Replace('\\', '/');
        if (!normalized.EndsWith('/'))
        {
            normalized += "/";
        }

        const string placeholder = "\"sourceRoot\":\"\"";
        if (!sourceMap.Contains(placeholder, StringComparison.Ordinal))
        {
            return sourceMap;
        }

        var encoded = EncodeSourceMapString(normalized);
        return sourceMap.Replace(placeholder, "\"sourceRoot\":" + encoded, StringComparison.Ordinal);
    }

    private static string EncodeSourceMapString(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            switch (character)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (character < 0x20)
                    {
                        builder.Append("\\u00");
                        builder.Append("0123456789abcdef"[character >> 4]);
                        builder.Append("0123456789abcdef"[character & 0x0f]);
                    }
                    else if (char.IsHighSurrogate(character) &&
                             i + 1 < value.Length &&
                             char.IsLowSurrogate(value[i + 1]))
                    {
                        builder.Append(character);
                        builder.Append(value[++i]);
                    }
                    else if (char.IsSurrogate(character))
                    {
                        builder.Append('\ufffd');
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static string GetEmissionRoot(CompilerProject project, IReadOnlyList<FileCompilation> files)
    {
        var root = project.Options.RootDir;
        if (root is null)
        {
            if (!string.IsNullOrEmpty(project.ConfigPath))
            {
                return project.Directory;
            }

            var sourceFiles = files
                .Where(file =>
                    !file.IsDeclarationFile &&
                    !project.TypeDirectiveFiles.Contains(file.Source.FilePath))
                .Select(static file => file.Source.FilePath)
                .ToArray();
            root = sourceFiles.Length > 0
                ? GetCommonDirectory(sourceFiles.Select(Path.GetDirectoryName)!)
                : files.Count > 0
                    ? GetCommonDirectory(files.Select(static file => Path.GetDirectoryName(file.Source.FilePath)!))
                    : project.Directory;
        }

        return root;
    }

    private static string GetCommonDirectory(IEnumerable<string> directories)
    {
        var parts = directories.Select(static directory => directory.Split(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar)).ToArray();
        if (parts.Length == 0)
        {
            return ".";
        }

        var common = new List<string>();
        var minimumLength = parts.Min(static part => part.Length);
        for (var i = 0; i < minimumLength; i++)
        {
            var candidate = parts[0][i];
            if (parts.All(part => string.Equals(part[i], candidate, StringComparison.OrdinalIgnoreCase)))
            {
                common.Add(candidate);
            }
            else
            {
                break;
            }
        }

        var result = string.Join(Path.DirectorySeparatorChar, common);
        return result.Length == 0 ? Path.DirectorySeparatorChar.ToString() : result;
    }

    private static string GetEmitRelativePath(string directory, string sourcePath)
    {
        try
        {
            return Path.GetRelativePath(directory, sourcePath).Replace('\\', '/');
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return sourcePath.Replace('\\', '/');
        }
    }

    private static OutputCollisionAnalysis AnalyzeOutputCollisions(
        CompilerProject project,
        IReadOnlyList<FileCompilation> files,
        string[] relativePaths,
        bool resolveJsonModule)
    {
        var comparison = PathComparer;
        var blockedPaths = new HashSet<string>(comparison);
        var inputPaths = new HashSet<string>(
            files.Select(static file => PathUtilities.GetFullPath(file.Source.FilePath)), comparison);
        var outputOwners = new Dictionary<string, List<FileCompilation>>(comparison);
        var inputOverwritePaths = new HashSet<string>(comparison);

        void Register(string path, FileCompilation file, bool checkInputOverwrite = true)
        {
            string fullPath;
            try
            {
                fullPath = PathUtilities.GetFullPath(path);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return;
            }

            if (!outputOwners.TryGetValue(fullPath, out var owners))
            {
                outputOwners[fullPath] = owners = [];
            }

            if (!owners.Contains(file))
            {
                owners.Add(file);
            }

            if (checkInputOverwrite && inputPaths.Contains(fullPath))
            {
                inputOverwritePaths.Add(fullPath);
            }
        }

        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            if (file.IsDeclarationFile || project.TypeDirectiveFiles.Contains(file.Source.FilePath))
            {
                continue;
            }

            var relative = relativePaths[index];
            if (file.IsJsonFile)
            {
                if (resolveJsonModule && project.Options.OutDir is not null)
                {
                    var jsonOutputPath = Path.Combine(project.Options.OutDir, relative);
                    bool sameAsInput;
                    try
                    {
                        sameAsInput = comparison.Equals(
                            PathUtilities.GetFullPath(jsonOutputPath),
                            PathUtilities.GetFullPath(file.Source.FilePath));
                    }
                    catch (Exception exception) when (
                        exception is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        sameAsInput = false;
                    }

                    if (!sameAsInput)
                    {
                        Register(jsonOutputPath, file);
                    }
                }

                continue;
            }

            var relativeOutputDirectory = Path.GetDirectoryName(relative);
            var outputDirectory = project.Options.OutDir is null
                ? Path.GetDirectoryName(file.Source.FilePath)!
                : project.Options.OutDir;
            if (project.Options.OutDir is not null && !string.IsNullOrEmpty(relativeOutputDirectory))
            {
                outputDirectory = Path.Combine(outputDirectory, relativeOutputDirectory);
            }

            var baseName = Path.GetFileNameWithoutExtension(relative);
            if (!project.Options.EmitDeclarationOnly)
            {
                var generatedFileName = baseName + GetJavaScriptOutputExtension(file.Source.FilePath, project.Options);
                Register(Path.Combine(outputDirectory, generatedFileName), file);
                if (project.Options.SourceMap)
                {
                    Register(Path.Combine(outputDirectory, generatedFileName + ".map"), file);
                }
            }

            if (project.Options.Declaration || project.Options.Composite == true)
            {
                var declarationOutputDirectory = outputDirectory;
                if (project.Options.DeclarationDir is not null)
                {
                    declarationOutputDirectory = project.Options.DeclarationDir;
                    if (!string.IsNullOrEmpty(relativeOutputDirectory))
                    {
                        declarationOutputDirectory = Path.Combine(declarationOutputDirectory, relativeOutputDirectory);
                    }
                }

                var declarationFileName = baseName + GetDeclarationOutputExtension(file.Source.FilePath);
                Register(Path.Combine(declarationOutputDirectory, declarationFileName), file);
                if (project.Options.DeclarationMap)
                {
                    Register(Path.Combine(declarationOutputDirectory, declarationFileName + ".map"), file);
                }
            }
        }

        var diagnostics = new List<Diagnostic>();
        foreach (var path in inputOverwritePaths)
        {
            blockedPaths.Add(path);
            diagnostics.Add(new Diagnostic(
                string.Empty,
                default,
                DiagnosticSeverity.Error,
                5055,
                DiagnosticMessages.Format(5055, path.Replace('\\', '/'))));
        }

        foreach (var (path, owners) in outputOwners)
        {
            if (owners.Count <= 1)
            {
                continue;
            }

            blockedPaths.Add(path);
            diagnostics.Add(new Diagnostic(
                string.Empty,
                default,
                DiagnosticSeverity.Error,
                5056,
                DiagnosticMessages.Format(5056, path.Replace('\\', '/'))));
        }

        diagnostics.Sort(static (left, right) =>
        {
            var codeComparison = left.Code.CompareTo(right.Code);
            return codeComparison != 0
                ? codeComparison
                : string.CompareOrdinal(left.Message, right.Message);
        });
        return new OutputCollisionAnalysis(blockedPaths, diagnostics);
    }

    private static FileEmitResult GenerateFileEmit(
        CompilerProject project,
        FileCompilation file,
        string relative,
        Dictionary<string, SourceFileSyntax> projectFileIndex,
        bool resolveJsonModule,
        ModuleResolver moduleResolver,
        ConcurrentDictionary<string, Lazy<JavaScriptEmitOptions>> javaScriptOptionsCache)
    {
        using var programContextScope = SemanticProgramContext.Enter(file.Semantics.ProgramContext);
        var artifacts = new List<EmitArtifact>(2);
        if (file.IsDeclarationFile || project.TypeDirectiveFiles.Contains(file.Source.FilePath))
        {
            return new FileEmitResult(artifacts, Skipped: false);
        }

        if (file.IsJsonFile)
        {
            if (!project.Options.EmitDeclarationOnly &&
                resolveJsonModule &&
                project.Options.OutDir is not null)
            {
                var jsonOutputPath = Path.Combine(project.Options.OutDir, relative);
                if (!string.Equals(
                        PathUtilities.GetFullPath(jsonOutputPath),
                        PathUtilities.GetFullPath(file.Source.FilePath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    var contentLength = file.Source.Length;
                    while (contentLength > 0 &&
                           file.Source[contentLength - 1] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                    {
                        contentLength--;
                    }

                    var newLine = string.Equals(project.Options.NewLine, "crlf", StringComparison.OrdinalIgnoreCase)
                        ? "\r\n"
                        : "\n";
                    var newLineBytes = Encoding.UTF8.GetBytes(newLine);
                    var bomLength = project.Options.EmitBOM ? 3 : 0;
                    var jsonBytes = new byte[bomLength + contentLength + newLineBytes.Length];
                    if (bomLength != 0)
                    {
                        jsonBytes[0] = 0xEF;
                        jsonBytes[1] = 0xBB;
                        jsonBytes[2] = 0xBF;
                    }

                    file.Source.Bytes[..contentLength].CopyTo(jsonBytes.AsSpan(bomLength));
                    newLineBytes.CopyTo(jsonBytes.AsSpan(bomLength + contentLength));
                    artifacts.Add(new EmitArtifact(jsonOutputPath, Text: null, Bytes: jsonBytes));
                }
                else
                {
                    artifacts.Add(new EmitArtifact(jsonOutputPath, Text: null, Bytes: null));
                }
            }

            return new FileEmitResult(artifacts, Skipped: false);
        }

        var relativeOutputDirectory = Path.GetDirectoryName(relative);
        var outputDirectory = project.Options.OutDir is null
            ? Path.GetDirectoryName(file.Source.FilePath)!
            : project.Options.OutDir;
        if (project.Options.OutDir is not null && !string.IsNullOrEmpty(relativeOutputDirectory))
        {
            outputDirectory = Path.Combine(outputDirectory, relativeOutputDirectory);
        }

        var baseName = Path.GetFileNameWithoutExtension(relative);
        var sourcePathInMap = GetEmitRelativePath(outputDirectory, file.Source.FilePath);
        if (!project.Options.EmitDeclarationOnly)
        {
            var generatedFileName = baseName + GetJavaScriptOutputExtension(file.Source.FilePath, project.Options);
            var javaScriptPath = Path.Combine(outputDirectory, generatedFileName);
            var javaScriptOptions = javaScriptOptionsCache.GetOrAdd(
                moduleResolver.GetJavaScriptEmitModuleKind(file.Source.FilePath),
                static (moduleKind, options) => CreateLazyJavaScriptEmitOptions(moduleKind, options),
                project.Options).Value;
            if (project.Options.SourceMap || project.Options.InlineSourceMap)
            {
                var sourceContent = project.Options.InlineSources
                    ? file.Source.ToString(new TextSpan(0, file.Source.Length))
                    : null;
                var emitResult = new JavaScriptEmitter(javaScriptOptions, file.Semantics).EmitWithSourceMap(
                    file.Syntax,
                    generatedFileName,
                    sourcePathInMap,
                    sourceContent,
                    project.Options.InlineSources);
                artifacts.Add(new EmitArtifact(javaScriptPath, emitResult.JavaScript, Bytes: null));
                if (!project.Options.InlineSourceMap)
                {
                    artifacts.Add(new EmitArtifact(
                        Path.Combine(outputDirectory, emitResult.SourceMapFileName),
                        emitResult.SourceMap,
                        Bytes: null));
                }
            }
            else
            {
                artifacts.Add(new EmitArtifact(
                    javaScriptPath,
                    new JavaScriptEmitter(javaScriptOptions, file.Semantics).Emit(file.Syntax),
                    Bytes: null));
            }
        }

        if (project.Options.Declaration || project.Options.Composite == true)
        {
            var declarationOutputDirectory = outputDirectory;
            if (project.Options.DeclarationDir is not null)
            {
                declarationOutputDirectory = project.Options.DeclarationDir;
                if (!string.IsNullOrEmpty(relativeOutputDirectory))
                {
                    declarationOutputDirectory = Path.Combine(declarationOutputDirectory, relativeOutputDirectory);
                }
            }

            var declarationDiagnosticCount = file.Diagnostics.Count;
            var declarationFileName = baseName + GetDeclarationOutputExtension(file.Source.FilePath);
            var declarationPath = Path.Combine(declarationOutputDirectory, declarationFileName);
            var declarationSourcePathInMap = GetEmitRelativePath(declarationOutputDirectory, file.Source.FilePath);
            var strictNullChecks = project.Options.EffectiveStrictNullChecks;
            if (project.Options.DeclarationMap)
            {
                var emitResult = new DeclarationEmitter(
                    strictNullChecks,
                    projectFileIndex,
                    project.Options.Module,
                    resolveJsonModule,
                    moduleResolver,
                    file.Diagnostics,
                    project.Options.NewLine).EmitWithSourceMap(
                    file.Syntax,
                    declarationFileName,
                    declarationSourcePathInMap);
                if (file.Diagnostics.Count > declarationDiagnosticCount)
                {
                    file.Diagnostics.SortAndDeduplicate();
                    return new FileEmitResult(artifacts, Skipped: true);
                }

                var declaration = ApplyDeclarationMapRoot(
                    emitResult.Declaration,
                    project.Options.MapRoot,
                    declarationFileName);
                var declarationSourceMap = ApplySourceMapSourceRoot(
                    emitResult.SourceMap,
                    project.Options.SourceRoot);
                artifacts.Add(new EmitArtifact(declarationPath, declaration, Bytes: null));
                artifacts.Add(new EmitArtifact(
                    Path.Combine(declarationOutputDirectory, emitResult.SourceMapFileName),
                    declarationSourceMap,
                    Bytes: null));
            }
            else
            {
                var declaration = new DeclarationEmitter(
                    strictNullChecks,
                    projectFileIndex,
                    project.Options.Module,
                    resolveJsonModule,
                    moduleResolver,
                    file.Diagnostics,
                    project.Options.NewLine).Emit(file.Syntax);
                if (file.Diagnostics.Count > declarationDiagnosticCount)
                {
                    file.Diagnostics.SortAndDeduplicate();
                    return new FileEmitResult(artifacts, Skipped: true);
                }

                artifacts.Add(new EmitArtifact(declarationPath, declaration, Bytes: null));
            }
        }

        return new FileEmitResult(artifacts, Skipped: false);
    }

    private static Lazy<JavaScriptEmitOptions> CreateLazyJavaScriptEmitOptions(
        string moduleKind,
        CompilerOptions options) =>
        new(() => CreateJavaScriptEmitOptions(options, moduleKind), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed record EmitArtifact(string Path, string? Text, byte[]? Bytes);

    private sealed record FileEmitResult(List<EmitArtifact> Artifacts, bool Skipped);

    private sealed record WriteCandidate(
        EmitArtifact Artifact,
        string FullPath,
        byte[]? DesiredBytes,
        bool UnchangedOnDisk);

    private sealed record OutputCollisionAnalysis(
        HashSet<string> BlockedPaths,
        List<Diagnostic> Diagnostics);
}
