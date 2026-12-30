using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

// The LSP host owns this internal session without expanding the public Core surface.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("tscs-lsp")]

namespace TypeScriptCS.Compilation;

internal readonly record struct SourceSyntaxCacheStats(int Hits, int Misses, int EntryCount, long Generation);

/// <summary>
/// Opt-in, explicit-lifetime syntax cache for D2 reuse experiments. It caches only immutable
/// SourceText/SourceFileSyntax pairs keyed by exact file path, parse flags, and decoded bytes;
/// SourceModule, binder, checker, diagnostics, symbols, and emit are always rebuilt per program.
/// The default one-shot compiler path never installs this cache in CompilationFileSystem.
/// </summary>
internal sealed class SourceSyntaxCache : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly HashSet<long> _activeGenerations = new();
    private readonly HashSet<long> _completedSincePrune = new();
    private readonly List<string> _staleKeys = new();
    private readonly AsyncLocal<long> _currentGeneration = new();
    private long _nextGeneration;
    private int _hits;
    private int _misses;
    private bool _disposed;

    internal int HitCount => Volatile.Read(ref _hits);

    internal int MissCount => Volatile.Read(ref _misses);

    internal int EntryCount
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    internal SourceSyntaxCacheStats Stats
    {
        get
        {
            lock (_gate)
            {
                return new SourceSyntaxCacheStats(_hits, _misses, _entries.Count, _nextGeneration);
            }
        }
    }

    internal GenerationScope BeginGeneration()
    {
        long generation;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation = ++_nextGeneration;
            _activeGenerations.Add(generation);
        }

        var previousGeneration = _currentGeneration.Value;
        _currentGeneration.Value = generation;
        return new GenerationScope(this, generation, previousGeneration);
    }

    /// <summary>
    /// Ends one generation scope. Inner scopes never prune entries while another generation is
    /// still active; when the outermost active scope ends, only entries touched or inserted by
    /// one of the generations completed since the previous prune are retained.
    /// </summary>
    private void EndGeneration(long generation, long previousGeneration)
    {
        var restoreGeneration = _currentGeneration.Value == generation;
        try
        {
            lock (_gate)
            {
                if (_disposed || !_activeGenerations.Remove(generation))
                {
                    return;
                }

                _completedSincePrune.Add(generation);
                if (_activeGenerations.Count != 0)
                {
                    return;
                }

                try
                {
                    _staleKeys.Clear();
                    foreach (var pair in _entries)
                    {
                        if (!_completedSincePrune.Contains(pair.Value.LastUsedGeneration))
                        {
                            _staleKeys.Add(pair.Key);
                        }
                    }

                    foreach (var key in _staleKeys)
                    {
                        _entries.Remove(key);
                    }
                }
                finally
                {
                    _staleKeys.Clear();
                    _completedSincePrune.Clear();
                }
            }
        }
        finally
        {
            if (restoreGeneration)
            {
                _currentGeneration.Value = previousGeneration;
            }
        }
    }

    internal bool TryParseModule(
        string filePath,
        bool isJson,
        bool experimentalDecorators,
        DiagnosticBag diagnostics,
        out SourceText source,
        out SourceFileSyntax syntax)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        ArgumentNullException.ThrowIfNull(diagnostics);

        long generation;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation = _currentGeneration.Value;
            if (generation <= 0 || !_activeGenerations.Contains(generation))
            {
                throw new InvalidOperationException(
                    "Syntax cache parsing requires an active syntax reuse generation.");
            }
        }

        // Read before taking the lock: a hit must still prove that the current virtual file
        // raw bytes match the cached entry exactly (including BOM / UTF-16 decode inputs).
        var rawBytes = CompilationFileSystem.ReadAllBytes(filePath);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_activeGenerations.Contains(generation))
            {
                throw new InvalidOperationException(
                    "The syntax reuse generation ended while a cached file was being read.");
            }

            if (_entries.TryGetValue(filePath, out var cached) &&
                cached.IsJson == isJson &&
                cached.ExperimentalDecorators == experimentalDecorators &&
                cached.RawBytes.AsSpan().SequenceEqual(rawBytes))
            {
                cached.LastUsedGeneration = generation;
                diagnostics.AppendRange(cached.ParseDiagnostics);
                source = cached.Source;
                syntax = cached.Syntax;
                Interlocked.Increment(ref _hits);
                return true;
            }
        }

        // Take ownership of one immutable copy before decoding. On the no-BOM path SourceText
        // and CacheEntry.RawBytes intentionally share this private array; it is never exposed
        // for mutation and no longer aliases the IFileSystem's returned buffer.
        var ownedRawBytes = rawBytes.ToArray();
        var decodedBytes = SourceTextDecoder.DecodeOwnedBytes(ownedRawBytes);
        source = SourceText.FromOwnedDecodedBytes(decodedBytes, filePath);
        var diagnosticStart = diagnostics.Count;
        if (isJson)
        {
            JsonModuleParser.Parse(source, diagnostics);
            var syntheticSource = SourceText.FromString("export {};\n", filePath);
            syntax = Compiler.ParseSourceFileRobust(syntheticSource, new DiagnosticBag());
        }
        else
        {
            syntax = Compiler.ParseSourceFileRobust(source, diagnostics, experimentalDecorators);
        }

        var addedDiagnosticCount = diagnostics.Count - diagnosticStart;
        var parseDiagnostics = new Diagnostic[addedDiagnosticCount];
        for (var index = 0; index < addedDiagnosticCount; index++)
        {
            parseDiagnostics[index] = diagnostics.Diagnostics[diagnosticStart + index];
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_activeGenerations.Contains(generation))
            {
                throw new InvalidOperationException(
                    "The syntax reuse generation ended while a cached file was being parsed.");
            }

            _entries[filePath] = new CacheEntry(
                source,
                syntax,
                parseDiagnostics,
                ownedRawBytes,
                isJson,
                experimentalDecorators,
                generation);
        }

        Interlocked.Increment(ref _misses);
        return false;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _entries.Clear();
            _activeGenerations.Clear();
            _completedSincePrune.Clear();
        }
    }

    private sealed class CacheEntry(
        SourceText source,
        SourceFileSyntax syntax,
        Diagnostic[] parseDiagnostics,
        byte[] rawBytes,
        bool isJson,
        bool experimentalDecorators,
        long lastUsedGeneration)
    {
        internal SourceText Source { get; } = source;
        internal SourceFileSyntax Syntax { get; } = syntax;
        internal Diagnostic[] ParseDiagnostics { get; } = parseDiagnostics;
        internal byte[] RawBytes { get; } = rawBytes;
        internal bool IsJson { get; } = isJson;
        internal bool ExperimentalDecorators { get; } = experimentalDecorators;
        internal long LastUsedGeneration { get; set; } = lastUsedGeneration;
    }

    internal sealed class GenerationScope : IDisposable
    {
        private SourceSyntaxCache? _owner;
        private readonly long _generation;
        private readonly long _previousGeneration;

        internal GenerationScope(
            SourceSyntaxCache owner,
            long generation,
            long previousGeneration)
        {
            _owner = owner;
            _generation = generation;
            _previousGeneration = previousGeneration;
        }

        internal long Generation => _generation;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.EndGeneration(_generation, _previousGeneration);
        }
    }
}

/// <summary>
/// Explicit owner for opt-in syntax reuse. Disposing the owner drops all cached syntax and source
/// references. Every compilation still builds fresh SourceModule, SemanticProgramContext, binder,
/// checker, symbols, diagnostics, and emit.
/// </summary>
internal sealed class SyntaxReuseSession : IDisposable
{
    private readonly SourceSyntaxCache _cache = new();
    private readonly Action<CompilerOptions>? _applyCommandLine;

    internal SyntaxReuseSession(Action<CompilerOptions>? applyCommandLine = null)
    {
        _applyCommandLine = applyCommandLine;
    }

    internal SourceSyntaxCache Cache => _cache;

    internal ProjectSnapshot CreateSnapshot(string projectPath, FileOverlay? overlay = null)
        => RunInGeneration(() => ProjectSnapshot.CreateAsync(
            projectPath,
            overlay,
            CancellationToken.None,
            _applyCommandLine).GetAwaiter().GetResult());

    internal ProjectSnapshot UpdateSnapshot(ProjectSnapshot previous, FileOverlay? overlay = null)
        => RunInGeneration(() => previous.Update(overlay));

    internal ProjectSnapshotCompilation CreateForDiagnostics(
        string projectPath,
        FileOverlay? overlay = null)
        => RunInGeneration(() => ProjectSnapshot.CreateForDiagnosticsAsync(
            projectPath,
            overlay,
            CancellationToken.None,
            checkpointObserver: null,
            applyCommandLine: _applyCommandLine).GetAwaiter().GetResult());

    internal Task<ProjectSnapshotCompilation> CreateForDiagnosticsAsync(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
        => RunInGenerationAsync(
            () => ProjectSnapshot.CreateForDiagnosticsAsync(
                projectPath,
                overlay,
                cancellationToken,
                checkpointObserver,
                _applyCommandLine,
                shouldCaptureQueryIndexForSyntaxErrors));

    internal ProjectSnapshotCompilation UpdateForDiagnostics(
        ProjectSnapshot previous,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
        => RunInGeneration(() => previous.UpdateForDiagnostics(
            overlay,
            cancellationToken,
            checkpointObserver: null,
            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors));

    internal ProjectSnapshotCompilation RefreshForDiagnostics(
        ProjectSnapshot previous,
        FileOverlay? overlay = null)
        => RunInGeneration(() => previous.RefreshForDiagnostics(overlay));

    internal Task<ProjectSnapshotCompilation> RefreshForDiagnosticsAsync(
        ProjectSnapshot previous,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
        => RunInGenerationAsync(
            () => previous.RefreshForDiagnosticsAsync(
                overlay,
                cancellationToken,
                checkpointObserver: null,
                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors));

    internal CompilationResult CompileSnapshot(ProjectSnapshot snapshot, bool emit = false)
        => RunInGeneration(() => snapshot.CompileSnapshot(emit: emit));

    internal T ExecuteInGeneration<T>(Func<T> operation) => RunInGeneration(operation);

    internal Task<T> ExecuteInGenerationAsync<T>(Func<Task<T>> operation) =>
        RunInGenerationAsync(operation);

    internal async Task<CompilationResult> CompileAsync(
        ProjectSnapshot snapshot,
        bool emit = false,
        CancellationToken cancellationToken = default)
    {
        return await RunInGenerationAsync(
            () => snapshot.CompileAsync(emit, cancellationToken)).ConfigureAwait(false);
    }

    public void Dispose() => _cache.Dispose();

    private T RunInGeneration<T>(Func<T> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        using var generation = _cache.BeginGeneration();
        using var cacheScope = CompilationFileSystem.UseSyntaxCache(_cache);
        return operation();
    }

    private async Task<T> RunInGenerationAsync<T>(Func<Task<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        using var generation = _cache.BeginGeneration();
        using var cacheScope = CompilationFileSystem.UseSyntaxCache(_cache);
        return await operation().ConfigureAwait(false);
    }
}
