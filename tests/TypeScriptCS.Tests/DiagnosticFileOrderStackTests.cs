using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class DiagnosticFileOrderStackTests
{
    [Fact]
    public void BuildDiagnosticFileOrderPreservesPostOrderAcrossCyclesSharedDependenciesAndUnresolvedEdges()
    {
        var directory = CreateVirtualDirectory();
        var a = CreateModule(Path.Combine(directory, "a.ts"));
        var b = CreateModule(Path.Combine(directory, "b.ts"));
        var c = CreateModule(Path.Combine(directory, "c.ts"));
        var d = CreateModule(Path.Combine(directory, "d.ts"));
        var e = CreateModule(Path.Combine(directory, "e.ts"));
        var f = CreateModule(Path.Combine(directory, "f.ts"));

        a.AddDiagnosticDependency(b.FilePath);
        a.AddDiagnosticDependency(Path.Combine(directory, "missing.ts"));
        a.AddDiagnosticDependency(c.FilePath);
        b.AddDiagnosticDependency(d.FilePath);
        b.AddDiagnosticDependency(a.FilePath);
        c.AddDiagnosticDependency(d.FilePath);
        c.AddDiagnosticDependency(e.FilePath);
        d.AddDiagnosticDependency(b.FilePath);
        e.AddDiagnosticDependency(d.FilePath);
        f.AddDiagnosticDependency(d.FilePath);

        var context = new ModuleLinkContext(
            [a, b, c, d, e, f],
            new CompilerOptions(),
            diagnosticRootFiles: [a.FilePath, f.FilePath]);

        AssertDiagnosticOrder(context.BuildDiagnosticFileOrder(), d, b, e, c, a, f);
        AssertDiagnosticOrder(context.BuildDiagnosticFileOrder(), d, b, e, c, a, f);
    }

    [Fact]
    public void BuildDiagnosticFileOrderHandlesBoundedDeepDependencyChainWithoutRecursion()
    {
        const int moduleCount = 50_000;
        var directory = CreateVirtualDirectory();
        var modules = new SourceModule[moduleCount];
        for (var i = 0; i < moduleCount; i++)
        {
            modules[i] = CreateModule(Path.Combine(directory, $"module-{i:D5}.ts"));
        }

        for (var i = 0; i < moduleCount - 1; i++)
        {
            modules[i].AddDiagnosticDependency(modules[i + 1].FilePath);
        }

        modules[^1].AddDiagnosticDependency(modules[0].FilePath);

        var context = new ModuleLinkContext(
            modules,
            new CompilerOptions(),
            diagnosticRootFiles: [modules[0].FilePath]);
        var order = context.BuildDiagnosticFileOrder();

        Assert.Equal(moduleCount, order.Count);
        for (var i = 0; i < moduleCount; i++)
        {
            Assert.Same(modules[moduleCount - 1 - i].Source, order[i]);
        }
    }

    [Fact]
    public void BuildDiagnosticFileOrderUsesRootOrderAndNoDependencyFastPath()
    {
        var directory = CreateVirtualDirectory();
        var first = CreateModule(Path.Combine(directory, "first.ts"));
        var second = CreateModule(Path.Combine(directory, "second.ts"));
        var third = CreateModule(Path.Combine(directory, "third.ts"));
        var normalizedRoot = Path.Combine(directory, "virtual", "..", "first.ts");
        var context = new ModuleLinkContext(
            [first, second, third],
            new CompilerOptions(),
            diagnosticRootFiles:
            [
                second.FilePath,
                Path.Combine(directory, "missing.ts"),
                normalizedRoot,
                second.FilePath,
            ]);

        AssertDiagnosticOrder(context.BuildDiagnosticFileOrder(), second, first, third);

        var orderedContext = new ModuleLinkContext([first, second, third], new CompilerOptions());
        AssertDiagnosticOrder(orderedContext.BuildDiagnosticFileOrder(), first, second, third);
    }

    [Fact]
    public void BuildDiagnosticFileOrderPreservesPlatformPathComparerAndFirstModuleIdentity()
    {
        var directory = CreateVirtualDirectory();
        var upperPath = Path.Combine(directory, "Alpha.ts");
        var lowerPath = Path.Combine(directory, "alpha.ts");
        var upper = CreateModule(upperPath);
        var duplicateUpper = CreateModule(upperPath);
        var lower = CreateModule(lowerPath);
        var differentCaseRoot = Path.Combine(directory, "ALPHA.ts");
        var context = new ModuleLinkContext(
            [upper, duplicateUpper, lower],
            new CompilerOptions(),
            diagnosticRootFiles: [differentCaseRoot]);

        if (OperatingSystem.IsWindows())
        {
            AssertDiagnosticOrder(context.BuildDiagnosticFileOrder(), upper);
        }
        else
        {
            AssertDiagnosticOrder(context.BuildDiagnosticFileOrder(), upper, lower);
        }
    }

    private static SourceModule CreateModule(string filePath)
    {
        var source = SourceText.FromString(string.Empty, filePath);
        var syntax = new SourceFileSyntax(
            source,
            Array.Empty<StatementSyntax>(),
            isExternalModule: false,
            hasAnyExport: false);
        return new SourceModule(filePath, source, syntax, new DiagnosticBag());
    }

    private static string CreateVirtualDirectory() =>
        Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-tests",
            "diagnostic-order-" + Guid.NewGuid().ToString("N"));

    private static void AssertDiagnosticOrder(
        IReadOnlyList<SourceText> actual,
        params SourceModule[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Same(expected[i].Source, actual[i]);
        }
    }
}
