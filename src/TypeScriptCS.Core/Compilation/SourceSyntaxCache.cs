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
    private long _generation;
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
                return new SourceSyntaxCacheStats(_hits, _misses, _entries.Count, _generation);
            }
        }
    }

    internal void BeginGeneration()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _generation++;
        }
    }

    /// <summary>
    /// Retains only entries touched or inserted in the current generation. At most one previous
    /// generation can be referenced by the cache owner; stale entries are dropped when the
    /// generation completes.
    /// </summary>
    internal void EndGeneration()
    {
        lock (_gate)
        {
            if (_disposed || _entries.Count == 0)
            {
                return;
            }

            var current = _generation;
            List<string>? stale = null;
            foreach (var pair in _entries)
            {
                if (pair.Value.LastUsedGeneration != current)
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
                cached.LastUsedGeneration = _generation;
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

        var parseDiagnostics = diagnostics.Diagnostics.ToArray();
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
                _generation);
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
        _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return ProjectSnapshot.Create(projectPath, overlay);
            }
        }
        finally
        {
            _cache.EndGeneration();
        }
    }

    internal ProjectSnapshot UpdateSnapshot(ProjectSnapshot previous, FileOverlay? overlay = null)
    {
        _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return previous.Update(overlay);
            }
        }
        finally
        {
            _cache.EndGeneration();
        }
    }

    internal CompilationResult CompileSnapshot(ProjectSnapshot snapshot, bool emit = false)
    {
        _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return snapshot.CompileSnapshot(emit: emit);
            }
        }
        finally
        {
            _cache.EndGeneration();
        }
    }

    internal async Task<CompilationResult> CompileAsync(
        ProjectSnapshot snapshot,
        bool emit = false,
        CancellationToken cancellationToken = default)
    {
        _cache.BeginGeneration();
        try
        {
            using (CompilationFileSystem.UseSyntaxCache(_cache))
            {
                return await snapshot.CompileAsync(emit, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _cache.EndGeneration();
        }
    }

    public void Dispose() => _cache.Dispose();
}
