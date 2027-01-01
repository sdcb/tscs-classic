using TypeScriptCS.Diagnostics;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Carries the active checker diagnostics while types are lazily materialized through
/// <see cref="TypeOperations"/>. The pinned checker reports mapped-property circularity at
/// the declaration site, so the deferred evaluator needs the current source and bag.
/// </summary>
internal sealed class SemanticDiagnosticContext
{
    [ThreadStatic]
    private static SemanticDiagnosticContext? t_current;

    private readonly HashSet<(int NameStart, int TypeStart)> _reportedMappedCycles = new();

    private SemanticDiagnosticContext(
        SourceText source,
        DiagnosticBag diagnostics,
        string? externalModuleSpecifier)
    {
        Source = source;
        Diagnostics = diagnostics;
        ExternalModuleSpecifier = externalModuleSpecifier;
    }

    public static SemanticDiagnosticContext? Current => t_current;

    public SourceText Source { get; }

    public DiagnosticBag Diagnostics { get; }

    public string? ExternalModuleSpecifier { get; }

    public bool StrictFunctionTypes { get; set; } = true;

    public static SemanticDiagnosticContext? Push(
        SourceText source,
        DiagnosticBag diagnostics,
        string? externalModuleSpecifier = null)
    {
        var previous = t_current;
        t_current = new SemanticDiagnosticContext(source, diagnostics, externalModuleSpecifier);
        return previous;
    }

    public static void Restore(SemanticDiagnosticContext? previous) => t_current = previous;

    public void ReportError(TextSpan span, int code, string message) =>
        Diagnostics.ReportError(Source, span, code, message);

    public bool TryRecordMappedCycle(int nameStart, int typeStart) =>
        _reportedMappedCycles.Add((nameStart, typeStart));
}
