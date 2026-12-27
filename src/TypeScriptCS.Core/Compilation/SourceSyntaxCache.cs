using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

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

    internal long BeginGeneration()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var generation = ++_nextGeneration;
            _activeGenerations.Add(generation);
            return generation;
        }
    }

    /// <summary>
    /// Ends one generation scope. Inner scopes never prune entries while another generation is
    /// still active; when the outermost active scope ends, only entries touched or inserted by
    /// one of the generations completed since the previous prune are retained.
    /// </summary>
    internal void EndGeneration(long generation)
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

            List<string>? stale = null;
            foreach (var pair in _entries)
            {
                if (!_completedSincePrune.Contains(pair.Value.LastUsedGeneration))
                {
                    (stale ??= []).Add(pair.Key);
                }
            }

            if (stale is not null)
            {
                foreach (var key in stale)
                {
                    _entries.Remove(key);
                }
            }

            _completedSincePrune.Clear();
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

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        // Read before taking the lock: a hit must still prove that the current virtual file
        // raw bytes match the cached entry exactly (including BOM / UTF-16 decode inputs).
        var rawBytes = CompilationFileSystem.ReadAllBytes(filePath);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_entries.TryGetValue(filePath, out var cached) &&
                cached.IsJson == isJson &&
                cached.ExperimentalDecorators == experimentalDecorators &&
                cached.RawBytes.AsSpan().SequenceEqual(rawBytes))
            {
                cached.LastUsedGeneration = _nextGeneration;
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
            _entries[filePath] = new CacheEntry(
                source,
                syntax,
                parseDiagnostics,
                ownedRawBytes,
                isJson,
                experimentalDecorators,
                _nextGeneration);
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
}

/// <summary>
/// Explicit owner for an opt-in syntax reuse experiment. Disposing the owner drops all cached
/// syntax and source references. Callers must still merge the D2 per-program semantic isolation
/// before relying on cached SourceText/Syntax instances across live programs.
/// </summary>
internal sealed class SyntaxReuseSession : IDisposable
{
    private readonly SourceSyntaxCache _cache = new();

    internal SourceSyntaxCache Cache => _cache;

    internal ProjectSnapshot CreateSnapshot(string projectPath, FileOverlay? overlay = null)
    {
        var generation = _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return ProjectSnapshot.Create(projectPath, overlay);
            }
        }
        finally
        {
            _cache.EndGeneration(generation);
        }
    }

    internal ProjectSnapshot UpdateSnapshot(ProjectSnapshot previous, FileOverlay? overlay = null)
    {
        var generation = _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return previous.Update(overlay);
            }
        }
        finally
        {
            _cache.EndGeneration(generation);
        }
    }

    internal CompilationResult CompileSnapshot(ProjectSnapshot snapshot, bool emit = false)
    {
        var generation = _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return snapshot.CompileSnapshot(emit: emit);
            }
        }
        finally
        {
            _cache.EndGeneration(generation);
        }
    }

    internal async Task<CompilationResult> CompileAsync(
        ProjectSnapshot snapshot,
        bool emit = false,
        CancellationToken cancellationToken = default)
    {
        var generation = _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return await snapshot.CompileAsync(emit, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _cache.EndGeneration(generation);
        }
    }

    public void Dispose() => _cache.Dispose();
}
