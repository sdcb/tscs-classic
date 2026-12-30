using System.Globalization;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Session;

/// <summary>
/// Immutable copy of one file's check-visible diagnostic surface. The constructor copies the
/// diagnostics before storing them, so a mutable DiagnosticBag owned by a compilation can never
/// mutate an acceptance input after capture.
/// </summary>
internal sealed class IncrementalFileDiagnosticSnapshot
{
    internal IncrementalFileDiagnosticSnapshot(
        string filePath,
        bool isDeclarationFile,
        bool isJsonFile,
        IEnumerable<Diagnostic> diagnostics)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        ArgumentNullException.ThrowIfNull(diagnostics);
        FilePath = filePath;
        IsDeclarationFile = isDeclarationFile;
        IsJsonFile = isJsonFile;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
    }

    internal string FilePath { get; }

    internal bool IsDeclarationFile { get; }

    internal bool IsJsonFile { get; }

    internal IReadOnlyList<Diagnostic> Diagnostics { get; }
}

/// <summary>
/// Immutable, detached projection of a check compilation. It intentionally owns only copied
/// diagnostics and path/flag strings; SourceText, syntax, binders, semantic models, checker
/// objects, and live DiagnosticBag instances are never retained.
/// </summary>
internal sealed class IncrementalDiagnosticSnapshot
{
    private IncrementalDiagnosticSnapshot(
        bool hasErrors,
        int exitCode,
        IEnumerable<Diagnostic> projectDiagnostics,
        IEnumerable<IncrementalFileDiagnosticSnapshot> files,
        IEnumerable<string> loadedLibraryFiles,
        bool emitSkipped,
        IEnumerable<string> emittedFiles)
    {
        HasErrors = hasErrors;
        ExitCode = exitCode;
        ProjectDiagnostics = Array.AsReadOnly(projectDiagnostics.ToArray());
        Files = Array.AsReadOnly(files.ToArray());
        LoadedLibraryFiles = Array.AsReadOnly(loadedLibraryFiles.ToArray());
        EmitSkipped = emitSkipped;
        EmittedFiles = Array.AsReadOnly(emittedFiles.ToArray());
    }

    internal bool HasErrors { get; }

    internal int ExitCode { get; }

    internal IReadOnlyList<Diagnostic> ProjectDiagnostics { get; }

    internal IReadOnlyList<IncrementalFileDiagnosticSnapshot> Files { get; }

    internal IReadOnlyList<string> LoadedLibraryFiles { get; }

    internal bool EmitSkipped { get; }

    internal IReadOnlyList<string> EmittedFiles { get; }

    internal int DiagnosticCount
    {
        get
        {
            var count = ProjectDiagnostics.Count;
            foreach (var file in Files)
            {
                count += file.Diagnostics.Count;
            }

            return count;
        }
    }

    internal static IncrementalDiagnosticSnapshot FromCompilation(
        CompilationResult result,
        bool emitRequested = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        var files = new IncrementalFileDiagnosticSnapshot[result.Files.Count];
        for (var index = 0; index < result.Files.Count; index++)
        {
            var file = result.Files[index];
            files[index] = new IncrementalFileDiagnosticSnapshot(
                file.Source.FilePath,
                file.IsDeclarationFile,
                file.IsJsonFile,
                file.Diagnostics.Diagnostics);
        }

        return new IncrementalDiagnosticSnapshot(
            result.HasErrors,
            CompilerExitCodes.FromResult(result, result.Project.Options, emitRequested),
            result.ProjectDiagnostics,
            files,
            result.LoadedLibraryFiles,
            result.EmitSkipped,
            result.EmittedFiles);
    }

    internal static IncrementalDiagnosticSnapshot Create(
        bool hasErrors,
        int exitCode,
        IEnumerable<Diagnostic> projectDiagnostics,
        IEnumerable<IncrementalFileDiagnosticSnapshot> files,
        IEnumerable<string> loadedLibraryFiles,
        bool emitSkipped,
        IEnumerable<string> emittedFiles) =>
        new(
            hasErrors,
            exitCode,
            projectDiagnostics,
            files,
            loadedLibraryFiles,
            emitSkipped,
            emittedFiles);
}

/// <summary>
/// Seam for producing the cold check reference used to accept a candidate semantic-reuse result.
/// Production uses one full ProjectSnapshot compilation; tests or a future oracle adapter can
/// supply the same immutable projection without exposing mutable compiler objects.
/// </summary>
internal interface IColdCompilationDifferential
{
    Task<IncrementalDiagnosticSnapshot> CaptureAsync(
        ProjectSnapshot snapshot,
        CancellationToken cancellationToken = default);
}

internal sealed class ProjectSnapshotColdCompilationDifferential : IColdCompilationDifferential
{
    internal static ProjectSnapshotColdCompilationDifferential Instance { get; } = new();

    public async Task<IncrementalDiagnosticSnapshot> CaptureAsync(
        ProjectSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var result = await snapshot.CompileAsync(emit: false, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return IncrementalDiagnosticSnapshot.FromCompilation(result, emitRequested: false);
    }
}

internal enum IncrementalAcceptanceDifferenceKind
{
    HasErrors,
    ExitCode,
    ProjectDiagnostics,
    FileSet,
    FileOrder,
    FileKind,
    FileDiagnostics,
    LoadedLibraries,
    EmitSkipped,
    EmittedFiles,
}

internal sealed record IncrementalAcceptanceDifference(
    IncrementalAcceptanceDifferenceKind Kind,
    string Path,
    string Detail);

internal sealed class IncrementalAcceptanceReport
{
    internal IncrementalAcceptanceReport(
        string candidateFingerprint,
        string coldFingerprint,
        int candidateDiagnosticCount,
        int coldDiagnosticCount,
        IEnumerable<IncrementalAcceptanceDifference> differences)
    {
        CandidateFingerprint = candidateFingerprint;
        ColdFingerprint = coldFingerprint;
        CandidateDiagnosticCount = candidateDiagnosticCount;
        ColdDiagnosticCount = coldDiagnosticCount;
        Differences = Array.AsReadOnly(differences.ToArray());
        Accepted = Differences.Count == 0;
    }

    internal bool Accepted { get; }

    internal string CandidateFingerprint { get; }

    internal string ColdFingerprint { get; }

    internal int CandidateDiagnosticCount { get; }

    internal int ColdDiagnosticCount { get; }

    internal IReadOnlyList<IncrementalAcceptanceDifference> Differences { get; }

    internal bool HasDifference(IncrementalAcceptanceDifferenceKind kind) =>
        Differences.Any(item => item.Kind == kind);
}

/// <summary>
/// Cold-compile differential gate for future semantic diagnostic reuse. Exact check-visible
/// parity is required for project diagnostics, per-file diagnostics, file order/flags, loaded
/// libraries, error state, exit code, and emit bookkeeping. This is not an emit-byte oracle.
/// </summary>
internal static class IncrementalReuseAcceptance
{
    internal static async Task<IncrementalAcceptanceReport> EvaluateAsync(
        CompilationResult candidate,
        ProjectSnapshot snapshot,
        IColdCompilationDifferential coldDifferential,
        CancellationToken cancellationToken = default,
        bool emitRequested = false)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(coldDifferential);
        cancellationToken.ThrowIfCancellationRequested();
        var candidateSnapshot = IncrementalDiagnosticSnapshot.FromCompilation(candidate, emitRequested);
        var coldSnapshot = await coldDifferential.CaptureAsync(snapshot, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return Compare(candidateSnapshot, coldSnapshot);
    }

    internal static IncrementalAcceptanceReport Compare(
        CompilationResult candidate,
        CompilationResult cold,
        bool emitRequested = false) =>
        Compare(
            IncrementalDiagnosticSnapshot.FromCompilation(candidate, emitRequested),
            IncrementalDiagnosticSnapshot.FromCompilation(cold, emitRequested));

    internal static IncrementalAcceptanceReport Compare(
        IncrementalDiagnosticSnapshot candidate,
        IncrementalDiagnosticSnapshot cold)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(cold);
        var differences = new List<IncrementalAcceptanceDifference>();

        if (candidate.HasErrors != cold.HasErrors)
        {
            differences.Add(new IncrementalAcceptanceDifference(
                IncrementalAcceptanceDifferenceKind.HasErrors,
                string.Empty,
                "candidate=" + candidate.HasErrors + ",cold=" + cold.HasErrors));
        }

        if (candidate.ExitCode != cold.ExitCode)
        {
            differences.Add(new IncrementalAcceptanceDifference(
                IncrementalAcceptanceDifferenceKind.ExitCode,
                string.Empty,
                "candidate=" + candidate.ExitCode.ToString(CultureInfo.InvariantCulture) +
                ",cold=" + cold.ExitCode.ToString(CultureInfo.InvariantCulture)));
        }

        CompareDiagnostics(
            IncrementalAcceptanceDifferenceKind.ProjectDiagnostics,
            string.Empty,
            "project",
            candidate.ProjectDiagnostics,
            cold.ProjectDiagnostics,
            differences);

        if (candidate.Files.Count != cold.Files.Count)
        {
            differences.Add(new IncrementalAcceptanceDifference(
                IncrementalAcceptanceDifferenceKind.FileSet,
                string.Empty,
                "candidate=" + candidate.Files.Count.ToString(CultureInfo.InvariantCulture) +
                ",cold=" + cold.Files.Count.ToString(CultureInfo.InvariantCulture)));
        }
        else
        {
            for (var index = 0; index < cold.Files.Count; index++)
            {
                var coldFile = cold.Files[index];
                var candidateFile = candidate.Files[index];
                if (!string.Equals(coldFile.FilePath, candidateFile.FilePath, StringComparison.Ordinal))
                {
                    differences.Add(new IncrementalAcceptanceDifference(
                        IncrementalAcceptanceDifferenceKind.FileOrder,
                        coldFile.FilePath,
                        "index=" + index.ToString(CultureInfo.InvariantCulture) +
                        ",candidate=" + candidateFile.FilePath +
                        ",cold=" + coldFile.FilePath));
                    continue;
                }

                if (coldFile.IsDeclarationFile != candidateFile.IsDeclarationFile ||
                    coldFile.IsJsonFile != candidateFile.IsJsonFile)
                {
                    differences.Add(new IncrementalAcceptanceDifference(
                        IncrementalAcceptanceDifferenceKind.FileKind,
                        coldFile.FilePath,
                        "candidate=" + DescribeFileKind(candidateFile) +
                        ",cold=" + DescribeFileKind(coldFile)));
                }

                CompareDiagnostics(
                    IncrementalAcceptanceDifferenceKind.FileDiagnostics,
                    coldFile.FilePath,
                    coldFile.FilePath,
                    candidateFile.Diagnostics,
                    coldFile.Diagnostics,
                    differences);
            }
        }

        if (!SequenceEqual(candidate.LoadedLibraryFiles, cold.LoadedLibraryFiles))
        {
            differences.Add(new IncrementalAcceptanceDifference(
                IncrementalAcceptanceDifferenceKind.LoadedLibraries,
                string.Empty,
                FormatSequenceDifference(candidate.LoadedLibraryFiles, cold.LoadedLibraryFiles)));
        }

        if (candidate.EmitSkipped != cold.EmitSkipped)
        {
            differences.Add(new IncrementalAcceptanceDifference(
                IncrementalAcceptanceDifferenceKind.EmitSkipped,
                string.Empty,
                "candidate=" + candidate.EmitSkipped + ",cold=" + cold.EmitSkipped));
        }

        if (!SequenceEqual(candidate.EmittedFiles, cold.EmittedFiles))
        {
            differences.Add(new IncrementalAcceptanceDifference(
                IncrementalAcceptanceDifferenceKind.EmittedFiles,
                string.Empty,
                FormatSequenceDifference(candidate.EmittedFiles, cold.EmittedFiles)));
        }

        return new IncrementalAcceptanceReport(
            ComputeFingerprint(candidate),
            ComputeFingerprint(cold),
            candidate.DiagnosticCount,
            cold.DiagnosticCount,
            differences);
    }

    private static void CompareDiagnostics(
        IncrementalAcceptanceDifferenceKind kind,
        string path,
        string scope,
        IReadOnlyList<Diagnostic> candidate,
        IReadOnlyList<Diagnostic> cold,
        List<IncrementalAcceptanceDifference> differences)
    {
        var commonCount = Math.Min(candidate.Count, cold.Count);
        for (var index = 0; index < commonCount; index++)
        {
            if (!DiagnosticsEqual(candidate[index], cold[index]))
            {
                differences.Add(new IncrementalAcceptanceDifference(
                    kind,
                    path,
                    scope + ":index=" + index.ToString(CultureInfo.InvariantCulture) +
                    ",candidate=" + DescribeDiagnostic(candidate[index]) +
                    ",cold=" + DescribeDiagnostic(cold[index])));
                return;
            }
        }

        if (candidate.Count != cold.Count)
        {
            differences.Add(new IncrementalAcceptanceDifference(
                kind,
                path,
                scope + ":count candidate=" + candidate.Count.ToString(CultureInfo.InvariantCulture) +
                ",cold=" + cold.Count.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static bool DiagnosticsEqual(Diagnostic candidate, Diagnostic cold) =>
        string.Equals(candidate.FilePath, cold.FilePath, StringComparison.Ordinal) &&
        candidate.Span.Start == cold.Span.Start &&
        candidate.Span.Length == cold.Span.Length &&
        candidate.Severity == cold.Severity &&
        candidate.Code == cold.Code &&
        string.Equals(candidate.Message, cold.Message, StringComparison.Ordinal);

    private static string DescribeDiagnostic(Diagnostic diagnostic) => string.Join(
        "|",
        diagnostic.FilePath,
        diagnostic.Span.Start.ToString(CultureInfo.InvariantCulture),
        diagnostic.Span.Length.ToString(CultureInfo.InvariantCulture),
        diagnostic.Severity.ToString(),
        diagnostic.Code.ToString(CultureInfo.InvariantCulture),
        diagnostic.Message);

    private static string DescribeFileKind(IncrementalFileDiagnosticSnapshot file) =>
        "declaration=" + file.IsDeclarationFile + ",json=" + file.IsJsonFile;

    private static bool SequenceEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatSequenceDifference(IReadOnlyList<string> candidate, IReadOnlyList<string> cold) =>
        "candidate=" + string.Join("\u001f", candidate) + ",cold=" + string.Join("\u001f", cold);

    private static string ComputeFingerprint(IncrementalDiagnosticSnapshot snapshot)
    {
        var parts = new List<string>
        {
            "hasErrors:" + snapshot.HasErrors,
            "exitCode:" + snapshot.ExitCode.ToString(CultureInfo.InvariantCulture),
            "projectDiagnostics:" + snapshot.ProjectDiagnostics.Count.ToString(CultureInfo.InvariantCulture),
        };
        AddDiagnostics(parts, snapshot.ProjectDiagnostics);
        parts.Add("files:" + snapshot.Files.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var file in snapshot.Files)
        {
            parts.Add(file.FilePath);
            parts.Add(file.IsDeclarationFile ? "declaration" : "source");
            parts.Add(file.IsJsonFile ? "json" : "not-json");
            parts.Add(file.Diagnostics.Count.ToString(CultureInfo.InvariantCulture));
            AddDiagnostics(parts, file.Diagnostics);
        }

        parts.Add("loadedLibraries:" + snapshot.LoadedLibraryFiles.Count.ToString(CultureInfo.InvariantCulture));
        parts.AddRange(snapshot.LoadedLibraryFiles);
        parts.Add("emitSkipped:" + snapshot.EmitSkipped);
        parts.Add("emittedFiles:" + snapshot.EmittedFiles.Count.ToString(CultureInfo.InvariantCulture));
        parts.AddRange(snapshot.EmittedFiles);
        return SnapshotHash.ComputeFingerprint("incremental-check-acceptance-v1", parts);
    }

    private static void AddDiagnostics(List<string> parts, IReadOnlyList<Diagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            parts.Add(DescribeDiagnostic(diagnostic));
        }
    }
}
