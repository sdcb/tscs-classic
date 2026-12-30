using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Bundled;
using TypeScriptCS.Session;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Process-bounded cache for the immutable, declaration-index portion of bundled libraries.
/// Entries contain only strings, arrays and frozen maps derived from a fixed content snapshot;
/// they never retain loaders, checkers, symbols, types, diagnostics or semantic program contexts.
/// Production uses <see cref="Shared"/>, backed by immutable embedded resources for the process
/// lifetime. Tests can create isolated snapshots with identical names and different bytes,
/// which are copied at construction so a later mutation of the caller's buffer cannot alter a
/// cached index or text.
/// </summary>
internal sealed class BundledLibraryCatalog
{
    private const int DefaultMaxPlanEntries = 64;

    private readonly Func<string, bool> _contains;
    private readonly Func<string, byte[]> _readBytes;
    private readonly int _maxPlanEntries;
    private readonly ConcurrentDictionary<string, Lazy<LibraryFile>> _files =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<LibraryPlan>> _plans =
        new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<PlanCacheEntry> _planOrder = new();
    private long _fileBuildCount;
    private long _planBuildCount;
    private long _planHitCount;
    private long _planEvictionCount;

    internal static BundledLibraryCatalog Shared { get; } = new(
        BundledLibs.Contains,
        BundledLibs.GetBytes,
        DefaultMaxPlanEntries);

    private BundledLibraryCatalog(
        Func<string, bool> contains,
        Func<string, byte[]> readBytes,
        int maxPlanEntries)
    {
        ArgumentNullException.ThrowIfNull(contains);
        ArgumentNullException.ThrowIfNull(readBytes);
        if (maxPlanEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPlanEntries));
        }

        _contains = contains;
        _readBytes = readBytes;
        _maxPlanEntries = maxPlanEntries;
    }

    /// <summary>
    /// Creates an isolated catalog from caller-supplied files. Bytes are copied so the catalog
    /// owns an immutable snapshot of the actual content for its whole lifetime.
    /// </summary>
    internal static BundledLibraryCatalog CreateSnapshot(
        IReadOnlyDictionary<string, byte[]> files,
        int maxPlanEntries = DefaultMaxPlanEntries)
    {
        ArgumentNullException.ThrowIfNull(files);
        var owned = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in files)
        {
            ArgumentException.ThrowIfNullOrEmpty(pair.Key);
            ArgumentNullException.ThrowIfNull(pair.Value);
            owned.Add(pair.Key, pair.Value.ToArray());
        }

        return new BundledLibraryCatalog(
            name => owned.ContainsKey(name),
            name => owned.TryGetValue(name, out var bytes)
                ? bytes
                : throw new FileNotFoundException($"Bundled library snapshot '{name}' was not found."),
            maxPlanEntries);
    }

    internal long FileBuildCount => Volatile.Read(ref _fileBuildCount);

    internal long PlanBuildCount => Volatile.Read(ref _planBuildCount);

    internal long PlanHitCount => Volatile.Read(ref _planHitCount);

    internal long PlanEvictionCount => Volatile.Read(ref _planEvictionCount);

    internal int FileCount => _files.Count;

    internal int PlanCount => _plans.Count;

    internal int MaxPlanEntries => _maxPlanEntries;

    internal LibraryFile GetFile(string fileName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        while (true)
        {
            if (_files.TryGetValue(fileName, out var existing))
            {
                return existing.Value;
            }

            var created = new Lazy<LibraryFile>(
                () => BuildFile(fileName),
                LazyThreadSafetyMode.ExecutionAndPublication);
            if (!_files.TryAdd(fileName, created))
            {
                continue;
            }

            try
            {
                var file = created.Value;
                Interlocked.Increment(ref _fileBuildCount);
                return file;
            }
            catch
            {
                RemoveFileEntry(fileName, created);
                throw;
            }
        }
    }

    internal LibraryPlan GetPlan(IReadOnlyList<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        if (roots.Count == 0)
        {
            return LibraryPlan.Empty;
        }

        var key = BuildRootKey(roots);
        while (true)
        {
            if (_plans.TryGetValue(key, out var existing))
            {
                var plan = existing.Value;
                Interlocked.Increment(ref _planHitCount);
                return plan;
            }

            var created = new Lazy<LibraryPlan>(
                () => BuildPlan(roots),
                LazyThreadSafetyMode.ExecutionAndPublication);
            if (!_plans.TryAdd(key, created))
            {
                continue;
            }

            var entry = new PlanCacheEntry(key, created);
            _planOrder.Enqueue(entry);
            try
            {
                var plan = created.Value;
                Interlocked.Increment(ref _planBuildCount);
                return plan;
            }
            catch
            {
                RemovePlanEntry(key, created);
                throw;
            }
            finally
            {
                TrimPlans();
            }
        }
    }

    private LibraryFile BuildFile(string fileName)
    {
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        var bytes = _readBytes(fileName);
        ArgumentNullException.ThrowIfNull(bytes);
        var text = Encoding.UTF8.GetString(bytes);
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);

        var referenceLibraries = new List<string>();
        foreach (Match match in BundledLibraryLoader.ReferenceLibPattern.Matches(text))
        {
            if (BundledLibraryLoader.TryResolveReferenceLibrary(match.Groups["name"].Value, out var referenced))
            {
                referenceLibraries.Add(referenced);
            }
        }

        var declarationNames = new List<string>();
        var seenDeclarations = new HashSet<string>(StringComparer.Ordinal);
        var matchCount = 0;
        foreach (Match match in BundledLibraryLoader.DeclarationPattern.Matches(text))
        {
            if ((++matchCount & 63) == 0)
            {
                CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
            }

            var name = match.Groups["name"].Value;
            if (seenDeclarations.Add(name))
            {
                declarationNames.Add(name);
            }
        }

        return new LibraryFile(
            fileName,
            text,
            ImmutableArray.CreateRange(referenceLibraries),
            ImmutableArray.CreateRange(declarationNames));
    }

    private LibraryPlan BuildPlan(IReadOnlyList<string> roots)
    {
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(roots);
        while (queue.Count > 0)
        {
            CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
            var fileName = queue.Dequeue();
            if (!_contains(fileName) || !seen.Add(fileName))
            {
                continue;
            }

            files.Add(fileName);
            var file = GetFile(fileName);
            foreach (var referencedLibrary in file.ReferenceLibraries)
            {
                queue.Enqueue(referencedLibrary);
            }
        }

        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var declarations = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var fileName in files)
        {
            CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
            var file = GetFile(fileName);
            texts[fileName] = file.Text;
            foreach (var name in file.DeclarationNames)
            {
                if (!declarations.TryGetValue(name, out var candidates))
                {
                    candidates = [];
                    declarations[name] = candidates;
                }

                if (!candidates.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                {
                    candidates.Add(fileName);
                }
            }
        }

        var frozenDeclarations = declarations.ToFrozenDictionary(
            static pair => pair.Key,
            static pair => ImmutableArray.CreateRange(pair.Value),
            StringComparer.Ordinal);
        return new LibraryPlan(
            ImmutableArray.CreateRange(files),
            texts.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            frozenDeclarations);
    }

    private void TrimPlans()
    {
        while (_plans.Count > _maxPlanEntries && _planOrder.TryDequeue(out var entry))
        {
            if (RemovePlanEntry(entry.Key, entry.Value))
            {
                Interlocked.Increment(ref _planEvictionCount);
            }
        }
    }

    private bool RemoveFileEntry(string key, Lazy<LibraryFile> value) =>
        ((ICollection<KeyValuePair<string, Lazy<LibraryFile>>>)_files)
            .Remove(new KeyValuePair<string, Lazy<LibraryFile>>(key, value));

    private bool RemovePlanEntry(string key, Lazy<LibraryPlan> value) =>
        ((ICollection<KeyValuePair<string, Lazy<LibraryPlan>>>)_plans)
            .Remove(new KeyValuePair<string, Lazy<LibraryPlan>>(key, value));

    private static string BuildRootKey(IReadOnlyList<string> roots)
    {
        var builder = new StringBuilder();
        foreach (var root in roots)
        {
            builder.Append(root.Length);
            builder.Append(':');
            builder.Append(root);
            builder.Append(';');
        }

        return builder.ToString();
    }

    private sealed record PlanCacheEntry(string Key, Lazy<LibraryPlan> Value);

    internal sealed class LibraryFile
    {
        internal LibraryFile(
            string fileName,
            string text,
            ImmutableArray<string> referenceLibraries,
            ImmutableArray<string> declarationNames)
        {
            FileName = fileName;
            Text = text;
            ReferenceLibraries = referenceLibraries;
            DeclarationNames = declarationNames;
        }

        internal string FileName { get; }

        internal string Text { get; }

        internal ImmutableArray<string> ReferenceLibraries { get; }

        internal ImmutableArray<string> DeclarationNames { get; }
    }

    internal sealed class LibraryPlan
    {
        internal static LibraryPlan Empty { get; } = new(
            ImmutableArray<string>.Empty,
            FrozenDictionary<string, string>.Empty,
            FrozenDictionary<string, ImmutableArray<string>>.Empty);

        internal LibraryPlan(
            ImmutableArray<string> enabledFiles,
            FrozenDictionary<string, string> texts,
            FrozenDictionary<string, ImmutableArray<string>> declarationIndex)
        {
            EnabledFiles = enabledFiles;
            Texts = texts;
            DeclarationIndex = declarationIndex;
        }

        internal ImmutableArray<string> EnabledFiles { get; }

        internal FrozenDictionary<string, string> Texts { get; }

        internal FrozenDictionary<string, ImmutableArray<string>> DeclarationIndex { get; }
    }
}
